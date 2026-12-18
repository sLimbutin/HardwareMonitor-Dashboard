package com.hardwaremonitor.android;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.view.View;

import java.util.Calendar;

/** Dim clock overlay shown when the sensor bridge stays unreachable. Tap to wake. */
final class ScreensaverView extends View {
    interface Listener {
        void onWake();
    }

    private Layout layout = new Layout();
    private Listener listener;
    private final Paint fill = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint text = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Typeface bold = Typeface.create("sans-serif", Typeface.BOLD);
    private final Typeface regular = Typeface.create("sans-serif", Typeface.NORMAL);

    ScreensaverView(Context context) {
        super(context);
        setClickable(true);
        setFocusable(false);
    }

    void setListener(Listener l) { listener = l; }
    void setLayout(Layout l) { if (l != null) layout = l; }
    Layout.Profile currentProfile() { return layout.matchProfile(""); }

    @Override
    protected void onDraw(Canvas canvas) {
        int w = getWidth(), h = getHeight();
        if (w <= 0 || h <= 0) return;
        float d = getResources().getDisplayMetrics().density;
        int bg = Layout.color(layout.themeColor(null, "--bg", "#05080F"), 0xFF05080F);
        canvas.drawColor(Layout.mix(bg, 0xFF000000, 0.72));
        float ox = 0f, oy = 0f;
        if (layout.pixelShift) {
            // Move the clock a few pixels every 15 minutes to protect the panel.
            Calendar cal = Calendar.getInstance();
            int slot = (cal.get(Calendar.MINUTE) / 15) % 4;
            float shift = 12f * d;
            ox = slot == 0 ? -shift : slot == 1 ? shift : slot == 2 ? -shift * 0.5f : shift * 0.5f;
            oy = slot == 0 ? -shift * 0.6f : slot == 1 ? shift * 0.6f : slot == 2 ? shift : -shift;
        }
        String[] clock = layout.clockParts();
        int accent = Layout.color(layout.themeColor(null, "--accent", "#67e8f9"), 0xFF67E8F9);
        float timePx = Math.min(w, h) * 0.30f;
        if (timePx < 40f * d) timePx = 40f * d;
        text.setTypeface(bold);
        text.setTextSize(timePx);
        text.setTextAlign(Paint.Align.CENTER);
        float tw = text.measureText(clock[0]);
        float maxW = w * 0.86f;
        if (tw > maxW && tw > 0f) {
            timePx = timePx * maxW / tw;
            text.setTextSize(timePx);
        }
        text.setColor(0xFFF0FDFA);
        Paint.FontMetrics fm = text.getFontMetrics();
        float centerY = h * 0.46f;
        float baseY = centerY - (fm.ascent + fm.descent) / 2f;
        canvas.drawText(clock[0], w / 2f + ox, baseY + oy, text);

        text.setTypeface(regular);
        float datePx = Math.max(14f * d, timePx * 0.14f);
        text.setTextSize(datePx);
        text.setColor(0xFF94A3B8);
        Paint.FontMetrics dfm = text.getFontMetrics();
        float dateBase = baseY + (fm.descent - fm.ascent) / 2f + datePx * 0.9f - dfm.ascent;
        canvas.drawText(clock[1], w / 2f + ox, dateBase + oy, text);

        float hintPx = 13f * d;
        text.setTextSize(hintPx);
        text.setColor(Layout.alpha(accent, 0.85));
        canvas.drawText(Loc.t("Tap to wake"), w / 2f + ox, h - 42f * d + oy, text);
        fill.setStyle(Paint.Style.FILL);
        fill.setColor(Layout.withAlpha(accent, 0.6f));
        canvas.drawCircle(w / 2f + ox, h - 42f * d - hintPx * 1.6f + oy, 4f * d, fill);
        if (isShown()) postInvalidateOnAnimation();
    }

    @Override
    public boolean onTouchEvent(android.view.MotionEvent event) {
        if (event.getActionMasked() == android.view.MotionEvent.ACTION_UP) {
            performClick();
            if (listener != null) listener.onWake();
        }
        return true;
    }

    @Override
    public boolean performClick() {
        super.performClick();
        return true;
    }
}
