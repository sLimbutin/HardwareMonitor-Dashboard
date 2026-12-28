package com.hardwaremonitor.android;

import java.util.HashMap;
import java.util.Locale;
import java.util.Map;

/** UI language helper. Follows the device language by default (English and Finnish). */
final class Loc {
    static String lang = "en";
    private static final Map<String, String> FI = new HashMap<>();

    static {
        // Connection pill and dashboard
        FI.put("Connected · 1 sensor", "Yhdistetty · 1 anturi");
        FI.put("Connected · ", "Yhdistetty · ");
        FI.put(" sensors", " anturia");
        FI.put("Connecting…", "Yhdistetään…");
        FI.put("No bridge", "Ei siltaa");
        FI.put("Searching…", "Haetaan…");
        FI.put("No cards on this page", "Tällä sivulla ei ole kortteja");
        FI.put("No cards yet", "Ei vielä kortteja");
        FI.put("No data", "Ei dataa");
        FI.put("Profile · ", "Profiili · ");
        FI.put("Tap to wake", "Napauta herättääksesi");

        // Connection popup and tutorial
        FI.put("Bridge connection", "Sillan yhteys");
        FI.put("PC bridge IP address (IP:port)", "Tietokoneen sillan IP-osoite (IP:portti)");
        FI.put("Access key (optional)", "Käyttöavain (valinnainen)");
        FI.put("Leave empty = no key", "Jätä tyhjäksi = ei avainta");
        FI.put("Save & Connect", "Tallenna ja yhdistä");
        FI.put("Find bridge", "Etsi silta");
        FI.put("Refresh", "Päivitä");
        FI.put("Close", "Sulje");
        FI.put("FIRST STEP", "ENSIMMÄINEN VAIHE");
        FI.put("Set the dashboard IP address", "Aseta kojelaudan IP-osoite");
        FI.put("This tablet shows live sensor data from your PC. Tap the connection pill at the top center of the screen to enter the PC bridge IP address (for example 192.168.1.50:8765).",
                "Tämä tabletti näyttää tietokoneesi live-anturitiedot. Napauta yläreunan keskellä olevaa yhteysmerkkiä ja anna tietokoneen sillan IP-osoite (esimerkiksi 192.168.1.50:8765).");
        FI.put("Set IP address", "Aseta IP-osoite");
        FI.put("Later", "Myöhemmin");
        FI.put("Searching for the bridge on the local network…", "Haetaan siltaa paikallisverkosta…");
        FI.put("Enter the bridge address first.", "Anna ensin sillan osoite.");
        FI.put("Found ", "Löytyi ");
        FI.put(". Press Save & Connect.", ". Paina Tallenna ja yhdistä.");
        FI.put("No bridge found. Enter the address by hand.", "Siltaa ei löytynyt. Anna osoite käsin.");
        FI.put("Push a layout from the companion app on your PC.", "Lähetä asettelu tietokoneen kumppanisovelluksesta.");
        FI.put("Tap the connection pill to set the PC bridge IP address.", "Napauta yhteysmerkkiä asettaaksesi tietokoneen sillan IP-osoitteen.");
        FI.put("Connecting to ", "Yhdistetään kohteeseen ");
        FI.put("Found bridge at ", "Silta löytyi: ");
        FI.put("No bridge found on the network.", "Siltaa ei löytynyt verkosta.");
        FI.put("Bridge moved to ", "Silta vaihtui osoitteeseen ");
        FI.put("...", "...");
        FI.put("…", "…");
        FI.put("Bridge: ", "Silta: ");
        FI.put("searching on the local network…", "haetaan paikallisverkosta…");
        FI.put("Searching for the bridge…", "Haetaan siltaa…");
        FI.put("Not connected", "Ei yhteyttä");
        FI.put("Tablet: ", "Tabletti: ");
        FI.put("View: ", "Näkymä: ");
        FI.put(" · layout rev ", " · asetteluversio ");

        // Update check
        FI.put("Updates", "Päivitykset");
        FI.put("Check for updates", "Tarkista päivitykset");
        FI.put("Checking for updates…", "Tarkistetaan päivityksiä…");
        FI.put("Update available: ", "Päivitys saatavilla: ");
        FI.put("Downloading update…", "Ladataan päivitystä…");
        FI.put("Installing update…", "Asennetaan päivitystä…");
        FI.put("Update failed: ", "Päivitys epäonnistui: ");
        FI.put("Open the release page to install it.", "Avaa julkaisusivu asentaaksesi sen.");
        FI.put("Install update", "Asenna päivitys");
        FI.put("Ready to install.", "Valmis asennettavaksi.");
        FI.put("The update file is missing.", "Päivitystiedosto puuttuu.");
        FI.put("Allow app installs for Hardware Monitor, then return to continue.", "Salli sovellusasennukset Hardware Monitorille ja palaa jatkaaksesi.");
        FI.put("Allow app installs to finish the update.", "Salli sovellusasennukset, niin päivitys viimeistellään.");
        FI.put("Could not download the update.", "Päivityksen lataus epäonnistui.");
        FI.put("Could not install the update.", "Päivityksen asennus epäonnistui.");
        FI.put("Update installed.", "Päivitys asennettiin.");
        FI.put("Confirm the update install.", "Vahvista päivityksen asennus.");
        FI.put("You have the latest version.", "Käytössäsi on uusin versio.");
        FI.put("Could not check for updates.", "Päivitysten tarkistus epäonnistui.");
        FI.put("Open release page", "Avaa julkaisusivu");
        FI.put("Current version: ", "Nykyinen versio: ");
        FI.put("current: ", "nykyinen: ");

        // Weather details popup
        FI.put("Weather", "Sää");
        FI.put("Feels like", "Tuntuu kuin");
        FI.put("Humidity", "Kosteus");
        FI.put("Wind", "Tuuli");
        FI.put("Precipitation", "Sade");
        FI.put("Pressure", "Paine");
        FI.put("Hourly forecast", "Tuntiennuste");
        FI.put("Daily forecast", "Päiväennuste");
        FI.put("No weather data", "Ei säätietoja");

        // Weather descriptions
        FI.put("Clear sky", "Selkeä taivas");
        FI.put("Mainly clear", "Pääosin selkeä");
        FI.put("Partly cloudy", "Puolipilvinen");
        FI.put("Overcast", "Pilvinen");
        FI.put("Fog", "Sumu");
        FI.put("Drizzle", "Tihkusade");
        FI.put("Freezing drizzle", "Jäätävä tihku");
        FI.put("Light rain", "Kevyt sade");
        FI.put("Rain", "Sade");
        FI.put("Heavy rain", "Rankkasade");
        FI.put("Freezing rain", "Jäätävä sade");
        FI.put("Light snow", "Kevyt lumisade");
        FI.put("Snow", "Lumisade");
        FI.put("Heavy snow", "Rankka lumisade");
        FI.put("Snow grains", "Lumirakeet");
        FI.put("Rain showers", "Sadekuurot");
        FI.put("Violent rain showers", "Rankat sadekuurot");
        FI.put("Snow showers", "Lumikuurot");
        FI.put("Thunderstorm", "Ukkosmyrsky");
        FI.put("Thunderstorm with hail", "Ukkosmyrsky ja rakeita");

        // Tablet dashboard edit mode + sensor/chart options
        FI.put("Edit layout", "Muokkaa asettelua");
        FI.put("Done", "Valmis");
        FI.put("Undo", "Kumoa");
        FI.put("Redo", "Tee uudelleen");
        FI.put("Locked from PC", "Lukittu tietokoneelta");
        FI.put("+ Sensor", "+ Anturi");
        FI.put("+ Chart", "+ Kaavio");
        FI.put("Sensor options", "Anturin asetukset");
        FI.put("Chart options", "Kaavion asetukset");
        FI.put("Label", "Nimi");
        FI.put("Sensor", "Anturi");
        FI.put("Font size", "Fonttikoko");
        FI.put("Decimals", "Desimaalit");
        FI.put("Convert", "Muunnos");
        FI.put("Linked chart", "Liitetty kaavio");
        FI.put("Alert threshold", "Hälytysraja");
        FI.put("Sparkline", "Pikkukäyrä");
        FI.put("Show min/max", "Näytä min/max");
        FI.put("Small", "Pieni");
        FI.put("Normal", "Normaali");
        FI.put("Large", "Suuri");
        FI.put("Sensor color", "Anturin väri");
        FI.put("Enable sensor color", "Käytä anturin väriä");
        FI.put("Base color", "Perusväri");
        FI.put("Thresholds", "Rajat");
        FI.put("Add threshold", "Lisää raja");
        FI.put("Value", "Arvo");
        FI.put("Color", "Väri");
        FI.put("Block position and size (%)", "Lohkon sijainti ja koko (%)");
        FI.put("Duplicate", "Kopioi");
        FI.put("Delete", "Poista");
        FI.put("Search sensors…", "Hae antureita…");
        FI.put("— No sensor —", "— Ei anturia —");
        FI.put("— Unassigned —", "— Ei liitetty —");
        FI.put("Missing: ", "Puuttuu: ");
        FI.put("Title", "Otsikko");
        FI.put("Display type", "Näyttötapa");
        FI.put("Chart", "Kaavio");
        FI.put("Gauge", "Mittari");
        FI.put("Bar", "Palkki");
        FI.put("Quick stats", "Pikatilastot");
        FI.put("Clock", "Kello");
        FI.put("Distribution", "Jakauma");
        FI.put("Ranking", "Sijoituslista");
        FI.put("Average", "Keskiarvo");
        FI.put("Minimum", "Minimi");
        FI.put("Maximum", "Maksimi");
        FI.put("Top processes", "Suurimmat prosessit");
        FI.put("Auto (from title or sensor)", "Automaattinen (otsikosta tai anturista)");
        FI.put("Off", "Pois");
        FI.put("Memory (RAM)", "Muisti (RAM)");
        FI.put("Memory (VRAM)", "Muisti (VRAM)");
        FI.put("Top process font size", "Prosessilistan fonttikoko");
        FI.put("Line width (1–8)", "Viivan paksuus (1–8)");
        FI.put("Fill area under line", "Täytä viivan ala");
        FI.put("Range minimum", "Alaraja");
        FI.put("Range maximum", "Yläraja");
        FI.put("Auto", "Automaattinen");
        FI.put("History window", "Historiaikkuna");
        FI.put("Compare sensor", "Vertailuanturi");
        FI.put("Compare color", "Vertailuväri");
        FI.put("Warning zone", "Varoitusvyöhyke");
        FI.put("Critical zone", "Kriittinen vyöhyke");
        FI.put("Multi-line", "Moniviiva");
        FI.put("Stacked area", "Pinottu alue");
        FI.put("Vertical bar", "Pystypalkki");
        FI.put("Default (chart points)", "Oletus (kaavion pisteet)");
        FI.put("Last 1 min", "Viimeiset 1 min");
        FI.put("Last 5 min", "Viimeiset 5 min");
        FI.put("Last 15 min", "Viimeiset 15 min");
        FI.put("Last 1 hour", "Viimeiset 1 tunti");
        FI.put("Last 3 hours", "Viimeiset 3 tuntia");
        FI.put("Last 6 hours", "Viimeiset 6 tuntia");
        FI.put("Last 24 hours", "Viimeiset 24 tuntia");
        FI.put("Dynamic color", "Dynaaminen väri");
        FI.put("Enable dynamic color", "Käytä dynaamista väriä");
        FI.put("Color sensor", "Värianturi");
        FI.put("Color sensor convert", "Värianturin muunnos");
        FI.put("None", "Ei mitään");
        FI.put("Auto speed", "Automaattinen nopeus");
        FI.put("Force %", "Pakota %");
        FI.put("Volts", "Voltit");
        FI.put("Watts", "Watit");
        FI.put("RPM", "RPM");
        FI.put("Bridge not connected. Layout not saved.", "Silta ei ole yhteydessä. Asettelua ei tallennettu.");
        FI.put("Layout saved.", "Asettelu tallennettu.");
        FI.put("Save failed: ", "Tallennus epäonnistui: ");
    }

    private Loc() {}

    static void apply(String setting) {
        String s = setting == null ? "auto" : setting.trim().toLowerCase(Locale.ROOT);
        if (s.isEmpty()) s = "auto";
        if ("auto".equals(s)) {
            String dev = Locale.getDefault().getLanguage();
            lang = "fi".equals(dev) ? "fi" : "en";
        } else {
            lang = "fi".equals(s) ? "fi" : "en";
        }
    }

    static String t(String en) {
        if (en == null || en.isEmpty() || !"fi".equals(lang)) return en == null ? "" : en;
        String fi = FI.get(en);
        return fi != null ? fi : en;
    }
}
