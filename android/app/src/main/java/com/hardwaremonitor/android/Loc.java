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
