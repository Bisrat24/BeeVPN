package com.beevpn;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.util.AttributeSet;
import android.view.View;

/** Keeps the last 20 latency samples and draws a small colored polyline. */
public class LatencySparkline extends View {

    private static final int MAX_SAMPLES = 20;
    private static final int GOOD = Color.parseColor("#10B981");
    private static final int MID = Color.parseColor("#FBBF24");
    private static final int BAD = Color.parseColor("#EF4444");
    private static final int DIM = Color.parseColor("#64748B");

    private final int[] mSamples = new int[MAX_SAMPLES];
    private final Paint mPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private int mCount = 0;
    private int mCurrent = -1;

    public LatencySparkline(Context context) {
        this(context, null);
    }

    public LatencySparkline(Context context, AttributeSet attrs) {
        super(context, attrs);
        mPaint.setStyle(Paint.Style.STROKE);
        mPaint.setStrokeCap(Paint.Cap.ROUND);
        mPaint.setStrokeJoin(Paint.Join.ROUND);
        mPaint.setStrokeWidth(3f * getResources().getDisplayMetrics().density);
    }

    public void addSample(int latencyMs) {
        if (mCount < MAX_SAMPLES) {
            mSamples[mCount++] = latencyMs;
        } else {
            System.arraycopy(mSamples, 1, mSamples, 0, MAX_SAMPLES - 1);
            mSamples[MAX_SAMPLES - 1] = latencyMs;
        }
        mCurrent = latencyMs;
        invalidate();
    }

    @Override
    protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        int w = getWidth();
        int h = getHeight();
        if (w <= 0 || h <= 0) return;

        mPaint.setColor(mCurrent < 0 ? DIM
                : (mCurrent < 90 ? GOOD : (mCurrent < 190 ? MID : BAD)));

        if (mCount == 0) {
            float y = h * 0.75f;
            canvas.drawLine(0, y, w, y, mPaint);
            return;
        }

        // Map 0..300ms to the view height; clip anything slower at the bottom.
        float step = mCount > 1 ? (float) w / (mCount - 1) : 0f;
        float prevX = 0f;
        float prevY = yFor(mSamples[0], h);
        for (int i = 1; i < mCount; i++) {
            float x = step * i;
            float y = yFor(mSamples[i], h);
            canvas.drawLine(prevX, prevY, x, y, mPaint);
            prevX = x;
            prevY = y;
        }
        if (mCount == 1) {
            canvas.drawCircle(0f, prevY, 2f, mPaint);
        }
    }

    private static float yFor(int latencyMs, int height) {
        float ratio = latencyMs < 0 ? 0f : Math.min(latencyMs, 300) / 300f;
        return height - 6f - ratio * (height - 12f);
    }
}
