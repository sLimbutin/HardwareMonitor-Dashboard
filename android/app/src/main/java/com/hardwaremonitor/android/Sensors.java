package com.hardwaremonitor.android;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

/** Sensor snapshot received from the bridge (/api/v1/sensors). */
final class SensorVal {
    final String id;
    final String group;
    final String name;
    final String unit;
    final double value;

    SensorVal(String id, String group, String name, String unit, double value) {
        this.id = id;
        this.group = group;
        this.name = name;
        this.unit = unit;
        this.value = value;
    }
}

final class WeatherHour {
    String time = "";
    double tempC = Double.NaN;
    int code = -1;
    int precipProb = 0;
}

final class WeatherDay {
    String date = "";
    int code = -1;
    double minC = Double.NaN;
    double maxC = Double.NaN;
}

final class WeatherInfo {
    boolean valid = false;
    double tempC = Double.NaN;
    double tempF = Double.NaN;
    double feelsC = Double.NaN;
    double humidity = Double.NaN;
    double windKmh = Double.NaN;
    double precipMm = Double.NaN;
    double pressureHpa = Double.NaN;
    int code = -1;
    boolean day = true;
    String city = "";
    final List<WeatherHour> hours = new ArrayList<>();
    final List<WeatherDay> days = new ArrayList<>();
}

final class ProcItem {
    final String name;
    final double value;

    ProcItem(String name, double value) {
        this.name = name == null ? "" : name;
        this.value = value;
    }
}

final class Snapshot {
    boolean connected = false;
    String error = "";
    String host = "";
    String game = "";
    String lang = "";
    int latencyMs = 0;
    long tickMs = 0;
    WeatherInfo weather = new WeatherInfo();
    final Map<String, SensorVal> byId = new HashMap<>();
    final List<SensorVal> catalog = new ArrayList<>();
    final Map<String, List<ProcItem>> procs = new HashMap<>();

    SensorVal get(String id) {
        if (id == null || id.isEmpty()) return null;
        return byId.get(id);
    }

    List<ProcItem> procsFor(String kind) {
        if (kind == null || kind.isEmpty()) return null;
        return procs.get(kind);
    }
}
