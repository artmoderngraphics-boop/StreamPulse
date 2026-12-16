package com.asa.streampulse.player

import android.content.Context
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.view.View
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.MimeTypes
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.datasource.DefaultHttpDataSource
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.drm.DefaultDrmSessionManagerProvider
import androidx.media3.exoplayer.source.DefaultMediaSourceFactory
import androidx.media3.ui.PlayerView
import com.asa.streampulse.model.ChannelItem
import org.videolan.libvlc.LibVLC
import org.videolan.libvlc.Media
import org.videolan.libvlc.MediaPlayer
import org.videolan.libvlc.util.VLCVideoLayout
import java.security.SecureRandom
import java.security.cert.X509Certificate
import javax.net.ssl.HttpsURLConnection
import javax.net.ssl.SSLContext
import javax.net.ssl.TrustManager
import javax.net.ssl.X509TrustManager

/**
 * Hybrid Dual-Engine Controller for Android Phone & Android TV:
 *  - Primary: AndroidX Media3 ExoPlayer with per-channel User-Agent, Referer, HLS/DASH & Widevine/ClearKey DRM!
 *  - Automatic Fallback: LibVLC Android (MPEG-TS, RTMP, RTSP, custom ports :1936/:2020, self-signed SSL, AC3)
 *  - Independent per-instance Audio Volume & Mute (Main TV vs Floating Mini TV never clash!)
 */
class DualStreamController(
    private val context: Context,
    private val exoView: PlayerView,
    private val vlcLayout: VLCVideoLayout,
    private val isMiniInstance: Boolean = false
) {

    companion object {
        private var sslRelaxed = false

        fun ensureRelaxedSslForIptv() {
            if (sslRelaxed) return
            runCatching {
                val trustAll = arrayOf<TrustManager>(object : X509TrustManager {
                    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) {}
                    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {}
                    override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
                })
                val sc = SSLContext.getInstance("TLS")
                sc.init(null, trustAll, SecureRandom())
                HttpsURLConnection.setDefaultSSLSocketFactory(sc.socketFactory)
                HttpsURLConnection.setDefaultHostnameVerifier { _, _ -> true }
                sslRelaxed = true
            }
        }
    }

    private var exoPlayer: ExoPlayer? = null
    private var libVlc: LibVLC? = null
    private var vlcPlayer: MediaPlayer? = null
    private var currentVlcMedia: Media? = null

    private val mainHandler = Handler(Looper.getMainLooper())
    private var currentChannel: ChannelItem? = null
    private var usingVlc = false
    private var isPlayingRequested = false
    private var isPaused = false
    private var volumePercent = if (isMiniInstance) 50 else 100
    private var isMuted = isMiniInstance
    private var reconnectAttempts = 0

    var forceVlcAlways: Boolean = false
    var autoReconnect: Boolean = true

    var onStatusChanged: ((String) -> Unit)? = null
    var onEngineChanged: ((String) -> Unit)? = null
    var onPlaybackStarted: (() -> Unit)? = null
    var onNowPlayingMeta: ((String) -> Unit)? = null

    private val reconnectRunnable = Runnable {
        val ch = currentChannel
        if (isPlayingRequested && ch != null) {
            val isDrmDash = ch.drmScheme.isNotEmpty() || ch.streamUrl.contains(".mpd", ignoreCase = true)
            playChannel(ch, forceVlcOverride = !isDrmDash, preserveReconnectCount = true)
        }
    }

    init {
        ensureRelaxedSslForIptv()
    }

    val activeChannel: ChannelItem?
        get() = currentChannel

    val muted: Boolean
        get() = isMuted

    val paused: Boolean
        get() = isPaused

    fun setVolume(percent: Int) {
        volumePercent = percent.coerceIn(0, 100)
        applyAudioState()
    }

    fun setMutedState(mute: Boolean) {
        isMuted = mute
        applyAudioState()
    }

    private fun applyAudioState() {
        val effectiveVolFloat = if (isMuted) 0f else (volumePercent / 100f)
        exoPlayer?.volume = effectiveVolFloat

        val effectiveVlcVol = if (isMuted) 0 else volumePercent
        vlcPlayer?.volume = effectiveVlcVol
    }

    fun playChannel(
        channel: ChannelItem,
        forceVlcOverride: Boolean = false,
        preserveReconnectCount: Boolean = false
    ) {
        mainHandler.removeCallbacks(reconnectRunnable)
        stopInternal(clearChannel = false)

        currentChannel = channel
        isPlayingRequested = true
        isPaused = false
        if (!preserveReconnectCount) reconnectAttempts = 0

        val url = channel.streamUrl.trim()
        onStatusChanged?.invoke("Connecting to ${channel.name}...")

        // Widevine / ClearKey / DASH (.mpd) MUST use ExoPlayer Media3 (LibVLC cannot decrypt Widevine DRM!)
        val requiresExoDrmOrDash = channel.drmScheme.isNotEmpty() || url.contains(".mpd", ignoreCase = true)
        if (requiresExoDrmOrDash) {
            playWithExoPlayer(channel)
            return
        }

        val hasCustomPort = Regex("""https?://[^/]+:\d+""", RegexOption.IGNORE_CASE).containsMatchIn(url)
        val needsVlcDirectly = forceVlcOverride ||
            forceVlcAlways ||
            isMiniInstance ||
            hasCustomPort ||
            url.startsWith("rtmp://", true) ||
            url.startsWith("rtsp://", true) ||
            url.startsWith("udp://", true) ||
            url.startsWith("mms://", true) ||
            url.endsWith(".ts", true)

        if (needsVlcDirectly) {
            playWithLibVlc(channel, isFallback = forceVlcOverride && !forceVlcAlways)
        } else {
            playWithExoPlayer(channel)
        }
    }

    private fun ensureExoInitialized() {
        if (exoPlayer != null) return
        val player = ExoPlayer.Builder(context).build()

        player.addListener(object : Player.Listener {
            override fun onPlaybackStateChanged(playbackState: Int) {
                when (playbackState) {
                    Player.STATE_BUFFERING -> onStatusChanged?.invoke("Buffering ${currentChannel?.name ?: ""}...")
                    Player.STATE_READY -> {
                        reconnectAttempts = 0
                        applyAudioState()
                        onStatusChanged?.invoke("Playing • ${currentChannel?.name ?: ""}")
                        onPlaybackStarted?.invoke()
                    }
                    Player.STATE_ENDED -> {
                        if (isPlayingRequested) scheduleReconnect()
                    }
                    else -> {}
                }
            }

            override fun onMediaMetadataChanged(mediaMetadata: MediaMetadata) {
                val title = mediaMetadata.title?.toString()?.trim()
                if (!title.isNullOrBlank()) {
                    onNowPlayingMeta?.invoke(title)
                }
            }

            override fun onPlayerError(error: PlaybackException) {
                val ch = currentChannel ?: return
                val isDrmStream = ch.drmScheme.isNotEmpty()
                if (isDrmStream) {
                    // Widevine DRM license failure cannot be solved by LibVLC — report clear error
                    onStatusChanged?.invoke("⚠️ DRM / Stream error (${error.errorCodeName})")
                    scheduleReconnect()
                } else {
                    onStatusChanged?.invoke("Switching to LibVLC Engine...")
                    playWithLibVlc(ch, isFallback = true)
                }
            }
        })
        exoView.player = player
        exoPlayer = player
    }

    @androidx.annotation.OptIn(androidx.media3.common.util.UnstableApi::class)
    private fun playWithExoPlayer(channel: ChannelItem) {
        usingVlc = false
        vlcLayout.visibility = View.GONE
        exoView.visibility = View.VISIBLE

        ensureExoInitialized()

        val url = channel.streamUrl.trim()
        val streamUa = channel.userAgent.ifBlank {
            "Mozilla/5.0 (Linux; Android 14; TV) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36"
        }

        val headers = mutableMapOf<String, String>()
        if (channel.referer.isNotBlank()) {
            headers["Referer"] = channel.referer
        }

        val streamHttpFactory = DefaultHttpDataSource.Factory()
            .setUserAgent(streamUa)
            .setDefaultRequestProperties(headers)
            .setAllowCrossProtocolRedirects(true)
            .setConnectTimeoutMs(12000)
            .setReadTimeoutMs(15000)

        val drmProvider = DefaultDrmSessionManagerProvider().apply {
            val drmUa = channel.drmUserAgent.ifBlank { streamUa }
            val drmHttpFactory = DefaultHttpDataSource.Factory()
                .setUserAgent(drmUa)
                .setAllowCrossProtocolRedirects(true)
                .setConnectTimeoutMs(12000)
                .setReadTimeoutMs(15000)
            setDrmHttpDataSourceFactory(drmHttpFactory)
        }

        val mediaSourceFactory = DefaultMediaSourceFactory(context)
            .setDataSourceFactory(streamHttpFactory)
            .setDrmSessionManagerProvider(drmProvider)

        val itemBuilder = MediaItem.Builder().setUri(Uri.parse(url))

        // Explicit MIME hint for .mpd / .m3u8 URLs that contain query parameters
        when {
            url.contains(".mpd", ignoreCase = true) -> itemBuilder.setMimeType(MimeTypes.APPLICATION_MPD)
            url.contains(".m3u8", ignoreCase = true) -> itemBuilder.setMimeType(MimeTypes.APPLICATION_M3U8)
        }

        // Attach Widevine / ClearKey / PlayReady DRM configuration when present in M3U (#KODIPROP)
        if (channel.drmScheme.isNotEmpty() && channel.drmLicenseUrl.isNotEmpty()) {
            val uuid = when (channel.drmScheme.lowercase()) {
                "widevine" -> C.WIDEVINE_UUID
                "clearkey" -> C.CLEARKEY_UUID
                "playready" -> C.PLAYREADY_UUID
                else -> C.WIDEVINE_UUID
            }
            val drmConfig = MediaItem.DrmConfiguration.Builder(uuid)
                .setLicenseUri(channel.drmLicenseUrl)
                .setMultiSession(false)
                .build()
            itemBuilder.setDrmConfiguration(drmConfig)
            onEngineChanged?.invoke("ExoPlayer DRM")
        } else {
            onEngineChanged?.invoke("ExoPlayer HD")
        }

        val mediaSource = mediaSourceFactory.createMediaSource(itemBuilder.build())
        exoPlayer?.let { player ->
            player.setMediaSource(mediaSource)
            applyAudioState()
            player.prepare()
            player.playWhenReady = true
        }
    }

    private fun ensureVlcInitialized() {
        if (vlcPlayer != null) return
        val options = arrayListOf(
            "--network-caching=2000",
            "--live-caching=2000",
            "--http-reconnect",
            "--gnutls-verify-trust=no",
            "--no-video-title-show"
        )
        if (isMiniInstance) {
            options.add("--avcodec-hw=none")
        }

        val vlc = LibVLC(context.applicationContext, options)
        val mp = MediaPlayer(vlc)
        mp.attachViews(vlcLayout, null, false, false)

        mp.setEventListener { event ->
            when (event.type) {
                MediaPlayer.Event.Playing -> {
                    mainHandler.post {
                        reconnectAttempts = 0
                        applyAudioState()
                        mainHandler.postDelayed({ applyAudioState() }, 250)
                        onStatusChanged?.invoke("Playing • ${currentChannel?.name ?: ""} (VLC)")
                        onPlaybackStarted?.invoke()
                    }
                }
                MediaPlayer.Event.EncounteredError -> {
                    mainHandler.post {
                        onStatusChanged?.invoke("Stream unavailable / retrying...")
                        scheduleReconnect()
                    }
                }
                MediaPlayer.Event.EndReached -> {
                    mainHandler.post {
                        if (isPlayingRequested) scheduleReconnect()
                    }
                }
            }
        }

        libVlc = vlc
        vlcPlayer = mp
    }

    private fun playWithLibVlc(channel: ChannelItem, isFallback: Boolean) {
        stopExoOnly()
        usingVlc = true
        exoView.visibility = View.GONE
        vlcLayout.visibility = View.VISIBLE

        val url = channel.streamUrl.trim()
        val ua = channel.userAgent.ifBlank { "VLC/3.0.20 LibVLC/3.0.20" }

        runCatching {
            ensureVlcInitialized()
            currentVlcMedia?.release()
            val media = Media(libVlc, Uri.parse(url)).apply {
                addOption(":network-caching=2000")
                addOption(":http-user-agent=$ua")
                if (channel.referer.isNotBlank()) {
                    addOption(":http-referrer=${channel.referer}")
                }
                if (isMiniInstance) {
                    setHWDecoderEnabled(false, false)
                }
            }
            currentVlcMedia = media
            onEngineChanged?.invoke(if (isFallback) "LibVLC (Fallback)" else "LibVLC Engine")
            applyAudioState()
            vlcPlayer?.media = media
            vlcPlayer?.play()
        }.onFailure {
            onStatusChanged?.invoke("VLC Error: ${it.localizedMessage}")
            scheduleReconnect()
        }
    }

    fun forceSwitchToVlc() {
        val ch = currentChannel ?: return
        if (ch.drmScheme.isNotEmpty()) {
            onStatusChanged?.invoke("Widevine DRM channel requires ExoPlayer DRM.")
            playWithExoPlayer(ch)
            return
        }
        playWithLibVlc(ch, isFallback = true)
    }

    fun togglePause(): Boolean {
        if (!isPlayingRequested) return false
        isPaused = !isPaused
        if (usingVlc) {
            if (isPaused) vlcPlayer?.pause() else vlcPlayer?.play()
        } else {
            exoPlayer?.playWhenReady = !isPaused
        }
        return isPaused
    }

    private fun scheduleReconnect() {
        if (!autoReconnect || !isPlayingRequested || currentChannel == null) return
        if (reconnectAttempts >= 3) {
            onStatusChanged?.invoke("⚠️ Stream link offline — select another channel.")
            return
        }
        reconnectAttempts++
        onStatusChanged?.invoke("Retrying stream ($reconnectAttempts/3)...")
        mainHandler.removeCallbacks(reconnectRunnable)
        mainHandler.postDelayed(reconnectRunnable, 3500L)
    }

    fun stop() {
        stopInternal(clearChannel = true)
    }

    private fun stopInternal(clearChannel: Boolean) {
        isPlayingRequested = false
        isPaused = false
        mainHandler.removeCallbacks(reconnectRunnable)
        stopExoOnly()
        stopVlcOnly()
        if (clearChannel) currentChannel = null
    }

    private fun stopExoOnly() {
        runCatching {
            exoPlayer?.stop()
            exoPlayer?.clearMediaItems()
        }
    }

    private fun stopVlcOnly() {
        runCatching {
            currentVlcMedia?.release()
            currentVlcMedia = null
            if (vlcPlayer?.isPlaying == true) {
                vlcPlayer?.stop()
            }
        }
    }

    fun releaseAll() {
        stopInternal(clearChannel = true)
        runCatching {
            exoView.player = null
            exoPlayer?.release()
            exoPlayer = null
        }
        runCatching {
            vlcPlayer?.detachViews()
            vlcPlayer?.release()
            vlcPlayer = null
            libVlc?.release()
            libVlc = null
        }
    }
}
