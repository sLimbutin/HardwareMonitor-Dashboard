param(
    [switch]$SkipBuild,
    [string]$SignPfx = $env:HWM_SIGN_PFX,
    [string]$SignPassword = $env:HWM_SIGN_PASSWORD,
    [string]$SignThumbprint = $env:HWM_SIGN_THUMBPRINT,
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $here
$version = "2.0.0-beta"

function Get-SignTool {
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($root in @("${env:ProgramFiles(x86)}\Windows Kits\10\bin", "$env:ProgramFiles\Windows Kits\10\bin")) {
        if (Test-Path $root) {
            $hit = Get-ChildItem $root -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
                Where-Object { $_.FullName -match '\\x64\\' -or $_.FullName -match '\\x86\\' } |
                Sort-Object FullName -Descending | Select-Object -First 1
            if ($hit) { return $hit.FullName }
        }
    }
    return $null
}

function Sign-File([string]$path) {
    if (-not $SignPfx -and -not $SignThumbprint) { return }
    $tool = Get-SignTool
    if (-not $tool) { throw "signtool.exe was not found. Install the Windows SDK or add signtool to PATH." }
    $signArgs = @("sign", "/fd", "sha256", "/tr", $TimestampUrl, "/td", "sha256")
    if ($SignThumbprint) {
        $signArgs += @("/sha1", $SignThumbprint)
    } else {
        $signArgs += @("/f", $SignPfx)
        if ($SignPassword) { $signArgs += @("/p", $SignPassword) }
    }
    $signArgs += $path
    & $tool @signArgs
    if ($LASTEXITCODE -ne 0) { throw "Code signing failed: $path" }
    Write-Host "Signed: $path"
}

if (-not $SignPfx -and -not $SignThumbprint) {
    Write-Host "Code signing not configured (set HWM_SIGN_PFX or HWM_SIGN_THUMBPRINT). Building unsigned files."
}

# 1. Publish the C# companion as a self-contained single-file Windows x64 app.
$pub = Join-Path $here "companion\publish"
if (-not $SkipBuild) {
    if (Test-Path $pub) { Remove-Item $pub -Recurse -Force }
    & dotnet publish (Join-Path $here "companion\HardwareMonitorCompanion.csproj") -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
        -p:DebugType=None -p:DebugSymbols=false -o $pub
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
}

$exe = Join-Path $pub "HardwareMonitorCompanion.exe"
if (-not (Test-Path $exe)) { throw "Companion exe not found: $exe" }
Sign-File $exe

# 2. Stage the files that go into the installer payload.
$stage = Join-Path $env:TEMP ("hwm_companion_payload_" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force $stage | Out-Null
New-Item -ItemType Directory -Force (Join-Path $stage "pawnio\modules") | Out-Null
Copy-Item $exe $stage -Force
Copy-Item "$here\pawnio\modules\*" (Join-Path $stage "pawnio\modules") -Force
Copy-Item "$here\installer\PawnIO_setup.exe" $stage -Force
Copy-Item "$here\README.md" $stage -Force
Copy-Item "$here\LICENSE" $stage -Force
Copy-Item "$here/companion/assets/fonts/OFL.txt" $stage -Force

$payload = Join-Path $here "installer\payload.zip"
if (Test-Path $payload) { Remove-Item $payload -Force }
Compress-Archive -Path "$stage\*" -DestinationPath $payload -CompressionLevel Optimal
Remove-Item $stage -Recurse -Force

# 3. Build the installer with the .NET Framework compiler that ships with Windows.
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc = "$fw\csc.exe"
$out = Join-Path $here "HardwareMonitorCompanion-Setup.exe"
if (Test-Path $out) { Remove-Item $out -Force }

& $csc /nologo /target:winexe /platform:anycpu /optimize+ /out:"$out" `
    /win32icon:"$here\installer\app.ico" `
    /win32manifest:"$here\installer\app.manifest" `
    /resource:"$payload",payload.zip `
    /reference:"$fw\System.dll" `
    /reference:"$fw\System.Core.dll" `
    /reference:"$fw\System.Drawing.dll" `
    /reference:"$fw\System.Windows.Forms.dll" `
    /reference:"$fw\System.IO.Compression.dll" `
    /reference:"$fw\System.IO.Compression.FileSystem.dll" `
    "$here\installer\Program.cs"
if ($LASTEXITCODE -ne 0) { throw "Installer build failed" }
Sign-File $out
Remove-Item $payload -Force -ErrorAction SilentlyContinue

# 4. Also make the portable zip (no installer).
$zip = Join-Path $here "HardwareMonitorCompanion-$version-win64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
$portable = Join-Path $env:TEMP ("hwm_companion_portable_" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force $portable | Out-Null
New-Item -ItemType Directory -Force (Join-Path $portable "pawnio\modules") | Out-Null
Copy-Item $exe $portable -Force
Copy-Item "$here\pawnio\modules\*" (Join-Path $portable "pawnio\modules") -Force
Copy-Item "$here\README.md" $portable -Force
Copy-Item "$here\LICENSE" $portable -Force
Copy-Item "$here/companion/assets/fonts/OFL.txt" $portable -Force
Compress-Archive -Path "$portable\*" -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $portable -Recurse -Force

# 5. Publish the Linux companion as a self-contained single-file linux-x64 app and pack a tar.gz.
$linuxPub = Join-Path $here "companion-linux\publish\linux-x64"
if (-not $SkipBuild) {
    if (Test-Path $linuxPub) { Remove-Item $linuxPub -Recurse -Force }
    & dotnet publish (Join-Path $here "companion-linux\HardwareMonitorCompanion.Linux.csproj") -c Release -r linux-x64 --self-contained true `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o $linuxPub
    if ($LASTEXITCODE -ne 0) { throw "Linux dotnet publish failed" }
}

$linuxExe = Join-Path $linuxPub "HardwareMonitorCompanion"
if (-not (Test-Path $linuxExe)) { throw "Linux companion not found: $linuxExe" }
$linuxStage = Join-Path $env:TEMP ("hwm_companion_linux_" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force $linuxStage | Out-Null
Copy-Item $linuxExe $linuxStage -Force
Copy-Item "$here\README.md" $linuxStage -Force
Copy-Item "$here\LICENSE" $linuxStage -Force
Copy-Item "$here\companion-linux\assets\layout-linux.json" (Join-Path $linuxStage "layout-linux.json") -Force
$linuxTar = Join-Path $here "HardwareMonitorCompanion-$version-linux-x64.tar.gz"
if (Test-Path $linuxTar) { Remove-Item $linuxTar -Force }
# Prefer Git's GNU tar, which can set the executable bit on Windows.
$gnuTar = Join-Path $env:ProgramFiles "Git\usr\bin\tar.exe"
if (Test-Path $gnuTar) {
    & $gnuTar --force-local --mode="u+rwx,go+rx" -czf "HardwareMonitorCompanion-$version-linux-x64.tar.gz" -C $linuxStage HardwareMonitorCompanion README.md LICENSE layout-linux.json
} else {
    & tar -czf $linuxTar -C $linuxStage HardwareMonitorCompanion README.md LICENSE layout-linux.json
}
if ($LASTEXITCODE -ne 0) { throw "Linux tar failed" }
Remove-Item $linuxStage -Recurse -Force

Write-Host "Done: $out"
Write-Host "Done: $zip"
Write-Host "Done: $linuxTar"
