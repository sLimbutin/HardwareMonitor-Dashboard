package com.hardwaremonitor.android;

import android.content.Context;
import android.graphics.Typeface;

import java.util.HashMap;
import java.util.Locale;
import java.util.Map;
import java.util.TreeMap;

/** Loads the bundled Google Fonts from assets/fonts and maps old system font names. */
final class Fonts {
    private static final Map<String, String[]> MAP = new TreeMap<>(String.CASE_INSENSITIVE_ORDER);
    private static final Map<String, Typeface[]> CACHE = new HashMap<>();

    static {
        MAP.put("Inter", new String[]{"Inter.ttf"});
        MAP.put("Roboto", new String[]{"Roboto.ttf"});
        MAP.put("Montserrat", new String[]{"Montserrat.ttf"});
        MAP.put("Open Sans", new String[]{"OpenSans.ttf"});
        MAP.put("Poppins", new String[]{"Poppins-Regular.ttf", "Poppins-Bold.ttf"});
        MAP.put("Lato", new String[]{"Lato-Regular.ttf", "Lato-Bold.ttf"});
        MAP.put("Barlow", new String[]{"Barlow-Regular.ttf", "Barlow-Bold.ttf"});
        MAP.put("Barlow Condensed", new String[]{"BarlowCondensed-Regular.ttf", "BarlowCondensed-Bold.ttf"});
        MAP.put("Fira Sans", new String[]{"FiraSans-Regular.ttf", "FiraSans-Bold.ttf"});
        MAP.put("Rubik", new String[]{"Rubik.ttf"});
        MAP.put("Quicksand", new String[]{"Quicksand.ttf"});
        MAP.put("Space Grotesk", new String[]{"SpaceGrotesk.ttf"});
        MAP.put("DM Sans", new String[]{"DMSans.ttf"});
        MAP.put("Outfit", new String[]{"Outfit.ttf"});
        MAP.put("Sora", new String[]{"Sora.ttf"});
        MAP.put("Manrope", new String[]{"Manrope.ttf"});
        MAP.put("Work Sans", new String[]{"WorkSans.ttf"});
        MAP.put("Oswald", new String[]{"Oswald.ttf"});
        MAP.put("Rajdhani", new String[]{"Rajdhani-Regular.ttf", "Rajdhani-Bold.ttf"});
        MAP.put("Chakra Petch", new String[]{"ChakraPetch-Regular.ttf", "ChakraPetch-Bold.ttf"});
        MAP.put("Exo 2", new String[]{"Exo2.ttf"});
        MAP.put("Orbitron", new String[]{"Orbitron.ttf"});
        MAP.put("Oxanium", new String[]{"Oxanium.ttf"});
        MAP.put("Teko", new String[]{"Teko.ttf"});
        MAP.put("JetBrains Mono", new String[]{"JetBrainsMono.ttf"});
        MAP.put("Space Mono", new String[]{"SpaceMono-Regular.ttf", "SpaceMono-Bold.ttf"});
        MAP.put("IBM Plex Mono", new String[]{"IBMPlexMono-Regular.ttf", "IBMPlexMono-Bold.ttf"});
        MAP.put("Share Tech Mono", new String[]{"ShareTechMono-Regular.ttf"});
        MAP.put("VT323", new String[]{"VT323-Regular.ttf"});
        MAP.put("Press Start 2P", new String[]{"PressStart2P-Regular.ttf"});
        MAP.put("Silkscreen", new String[]{"Silkscreen-Regular.ttf", "Silkscreen-Bold.ttf"});
        MAP.put("Courier Prime", new String[]{"CourierPrime-Regular.ttf", "CourierPrime-Bold.ttf"});
        MAP.put("Playfair Display", new String[]{"PlayfairDisplay.ttf"});
        MAP.put("PT Sans", new String[]{"PT_Sans-Web-Regular.ttf", "PT_Sans-Web-Bold.ttf"});
        MAP.put("Kanit", new String[]{"Kanit-Regular.ttf", "Kanit-Bold.ttf"});
        MAP.put("Prompt", new String[]{"Prompt-Regular.ttf", "Prompt-Bold.ttf"});
        MAP.put("Mitr", new String[]{"Mitr-Regular.ttf", "Mitr-Bold.ttf"});
        MAP.put("Hind", new String[]{"Hind-Regular.ttf", "Hind-Bold.ttf"});
        MAP.put("Mukta", new String[]{"Mukta-Regular.ttf", "Mukta-Bold.ttf"});
        MAP.put("Bebas Neue", new String[]{"BebasNeue-Regular.ttf"});
        MAP.put("Anton", new String[]{"Anton-Regular.ttf"});
        MAP.put("Righteous", new String[]{"Righteous-Regular.ttf"});
        MAP.put("Audiowide", new String[]{"Audiowide-Regular.ttf"});
        MAP.put("Pacifico", new String[]{"Pacifico-Regular.ttf"});
        MAP.put("Lobster", new String[]{"Lobster-Regular.ttf"});
        MAP.put("Varela Round", new String[]{"VarelaRound-Regular.ttf"});
        MAP.put("Caveat", new String[]{"Caveat.ttf"});
        MAP.put("Comfortaa", new String[]{"Comfortaa.ttf"});
        MAP.put("Fredoka", new String[]{"Fredoka.ttf"});
        MAP.put("Baloo 2", new String[]{"Baloo2.ttf"});
        MAP.put("Catamaran", new String[]{"Catamaran.ttf"});
        MAP.put("IBM Plex Sans", new String[]{"IBMPlexSans.ttf"});
    }

    private Fonts() {}

    static String normalize(String name) {
        if (name == null) return "Inter";
        String n = name.trim();
        if (n.isEmpty()) return "Inter";
        if (MAP.containsKey(n)) return n;
        String lf = n.toLowerCase(Locale.ROOT);
        if (lf.contains("mono") || lf.contains("consolas") || lf.contains("courier")) return "JetBrains Mono";
        if (lf.contains("serif") || lf.contains("georgia") || lf.contains("times") || lf.contains("cambria")) return "Playfair Display";
        if (lf.equals("sans-serif") || lf.equals("segoe ui") || lf.equals("arial") || lf.equals("calibri")
                || lf.equals("tahoma") || lf.equals("verdana") || lf.equals("helvetica")) return "Inter";
        return "Inter";
    }

    /** Returns {regular, bold, medium} typefaces for the requested family. */
    static Typeface[] get(Context ctx, String name) {
        String key = normalize(name);
        Typeface[] cached = CACHE.get(key);
        if (cached != null) return cached;
        Typeface regular = null, bold = null;
        String[] files = MAP.get(key);
        if (files != null) {
            try {
                regular = Typeface.createFromAsset(ctx.getAssets(), "fonts/" + files[0]);
                if (files.length > 1) bold = Typeface.createFromAsset(ctx.getAssets(), "fonts/" + files[1]);
            } catch (Exception ignored) {
                regular = null;
                bold = null;
            }
        }
        if (regular == null) {
            regular = Typeface.create("sans-serif", Typeface.NORMAL);
            bold = Typeface.create("sans-serif", Typeface.BOLD);
        } else if (bold == null) {
            bold = Typeface.create(regular, Typeface.BOLD);
        }
        Typeface[] out = new Typeface[]{regular, bold, regular};
        CACHE.put(key, out);
        return out;
    }
}
