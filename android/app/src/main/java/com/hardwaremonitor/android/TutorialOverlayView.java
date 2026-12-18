package com.hardwaremonitor.android;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.PorterDuff;
import android.graphics.PorterDuffXfermode;
import android.graphics.RectF;
import android.os.SystemClock;
import android.view.View;

/**
 * First-launch tutorial overlay: dims the dashboard, cuts a rounded hole around the connection
 * status pill at the top center and draws pulsing rings so the user sees where the IP setting lives.
 */
final class TutorialOverlayView extends View {
    private DashboardView dashboard;
    private final Paint scrimPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint clearPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint ringPaint = new Paint(Paint.ANTI_ALIAS_FLAG);

    TutorialOverlayView(Context context) {
        super(context);
        setClickable(true);
        setFocusable(false);
        ringPaint.setStyle(Paint.Style.STROKE);
        ringPaint.setStrokeCap(Paint.Cap.ROUND);
        clearPaint.setXfermode(new PorterDuffXfermode(PorterDuff.Mode.CLEAR));
    }

    void setDashboard(DashboardView v) {
        dashboard = v;
    }

    @Override
    protected void onDraw(Canvas canvas) {
        int w = getWidth(), h = getHeight();
        if (w <= 0 || h <= 0) return;
        float d = getResources().getDisplayMetrics().density;

        RectF pill = dashboard != null ? dashboard.getPillBounds() : new RectF();
        if (pill.width() <= 1f || pill.height() <= 1f) {
            // Dashboard has not drawn yet: use the expected top-center pill position.
            pill.set(w / 2f - 130f * d, 14f * d, w / 2f + 130f * d, 54f * d);
        }
        float pad = 9f * d;
        RectF hole = new RectF(pill.left - pad, pill.top - pad, pill.right + pad, pill.bottom + pad);
        float rad = hole.height() / 2f;

        // Dim everything except the pill area.
        int save = canvas.saveLayer(0f, 0f, w, h, null);
        canvas.drawColor(0xC4070D18);
        canvas.drawRoundRect(hole, rad, rad, clearPaint);
        canvas.restoreToCount(save);

        // Pulse: two expanding rings that fade out, plus a steady accent outline.
        long now = SystemClock.uptimeMillis();
        float phase = (now % 1600L) / 1600f;
        for (int i = 0; i < 2; i++) {
            float p = (phase + i * 0.5f) % 1f;
            float grow = p * 15f * d;
            float alpha = 1f - p;
            ringPaint.setColor(Layout.withAlpha(0xFF67E8F9, 0.62f * alpha));
            ringPaint.setStrokeWidth((2.4f - p * 1.2f) * d);
            canvas.drawRoundRect(new RectF(hole.left - grow, hole.top - grow, hole.right + grow, hole.bottom + grow),
                    rad + grow, rad + grow, ringPaint);
        }
        ringPaint.setColor(Layout.withAlpha(0xFF67E8F9, 0.95f));
        ringPaint.setStrokeWidth(2.2f * d);
        canvas.drawRoundRect(hole, rad, rad, ringPaint);

        if (isShown()) postInvalidateOnAnimation();
    }

    @Override
    public boolean onTouchEvent(android.view.MotionEvent event) {
        // Consume touches so the dashboard below does not react while the tutorial is open.
        return true;
    }
}
