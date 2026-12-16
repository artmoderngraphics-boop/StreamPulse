package com.asa.streampulse.ui

import android.content.Context
import android.graphics.Canvas
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Shader
import android.util.AttributeSet
import android.view.View
import kotlin.math.abs
import kotlin.random.Random

class RadioEqualizerView @JvmOverloads constructor(
    context: Context,
    attrs: AttributeSet? = null
) : View(context, attrs) {

    private val barCount = 18
    private val heights = FloatArray(barCount) { 0.15f }
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val rect = RectF()
    private var animating = false

    private val tickRunnable = object : Runnable {
        override fun run() {
            if (!animating) return
            for (i in 0 until barCount) {
                val centerFactor = 1f - abs((i - barCount / 2f) / (barCount / 2f)) * 0.45f
                val target = (0.18f + Random.nextFloat() * 0.82f) * centerFactor
                heights[i] = heights[i] * 0.38f + target * 0.62f
            }
            invalidate()
            postDelayed(this, 90L)
        }
    }

    fun setPlaying(playing: Boolean) {
        animating = playing
        removeCallbacks(tickRunnable)
        if (playing) {
            post(tickRunnable)
        } else {
            for (i in 0 until barCount) heights[i] = 0.14f
            invalidate()
        }
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        if (h > 0) {
            paint.shader = LinearGradient(
                0f, 0f, 0f, h.toFloat(),
                0xFF38BDF8.toInt(),
                0xFF6366F1.toInt(),
                Shader.TileMode.CLAMP
            )
        }
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        if (width <= 0 || height <= 0) return

        val totalSlot = width.toFloat() / barCount
        val barW = totalSlot * 0.58f
        val gap = (totalSlot - barW) / 2f

        for (i in 0 until barCount) {
            val left = i * totalSlot + gap
            val barH = (height * heights[i]).coerceAtLeast(8f)
            val top = height - barH
            rect.set(left, top, left + barW, height.toFloat())
            canvas.drawRoundRect(rect, barW / 2f, barW / 2f, paint)
        }
    }
}
