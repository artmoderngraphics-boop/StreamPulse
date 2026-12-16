package com.asa.streampulse.service

import com.asa.streampulse.model.ChannelItem
import com.asa.streampulse.model.MediaCategory
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.net.HttpURLConnection
import java.net.URL
import java.util.UUID

object M3uParser {

    private val attrRegex = Regex("""([a-zA-Z0-9_-]+)\s*=\s*"([^"]*)"""")
    private val radioKeywords = listOf("radio", "fm", "audio", "mp3", "aac", "shoutcast", "icecast", "somafm")

    suspend fun downloadText(urlString: String): String = withContext(Dispatchers.IO) {
        val conn = (URL(urlString.trim()).openConnection() as HttpURLConnection).apply {
            connectTimeout = 9000
            readTimeout = 12000
            instanceFollowRedirects = true
            setRequestProperty("User-Agent", "Mozilla/5.0 (Android 14; TV) ASAStreamPulse/1.0 TiviMate/4.7.0 VLC/3.6.0")
        }
        try {
            val code = conn.responseCode
            if (code !in 200..299) {
                throw IllegalStateException("HTTP $code from server")
            }
            conn.inputStream.bufferedReader(Charsets.UTF_8).use { it.readText() }
        } finally {
            conn.disconnect()
        }
    }

    fun parseM3uContent(content: String): Pair<List<ChannelItem>, String> {
        val channels = mutableListOf<ChannelItem>()
        var discoveredEpg = ""
        if (content.isBlank()) return channels to discoveredEpg

        if (content.contains("#EXT-X-STREAM-INF", ignoreCase = true)) {
            return channels to discoveredEpg
        }

        val lines = content.lines()
        var pendingAttrs: Map<String, String> = emptyMap()
        var pendingTitle = ""
        var pendingExtGrp = ""
        var pendingUserAgent = ""
        var pendingReferer = ""
        var pendingDrmScheme = ""
        var pendingDrmLicenseUrl = ""
        var pendingDrmUserAgent = ""

        for (raw in lines) {
            val line = raw.trim()
            if (line.isEmpty()) continue

            if (line.startsWith("#EXTM3U", ignoreCase = true)) {
                val headerAttrs = extractAttributes(line)
                discoveredEpg = headerAttrs["url-tvg"] ?: headerAttrs["x-tvg-url"] ?: ""
                continue
            }

            if (line.startsWith("#EXTINF:", ignoreCase = true)) {
                pendingAttrs = extractAttributes(line)
                val commaIdx = line.lastIndexOf(',')
                pendingTitle = if (commaIdx >= 0 && commaIdx < line.length - 1) {
                    line.substring(commaIdx + 1).trim()
                } else {
                    "Channel ${channels.size + 1}"
                }
                pendingAttrs["http-user-agent"]?.takeIf { it.isNotBlank() }?.let { pendingUserAgent = it }
                pendingAttrs["http-referrer"]?.takeIf { it.isNotBlank() }?.let { pendingReferer = it }
                continue
            }

            if (line.startsWith("#EXTGRP:", ignoreCase = true)) {
                pendingExtGrp = line.substring(8).trim()
                continue
            }

            // Support #EXTVLCOPT:http-user-agent=... and #EXTVLCOPT:http-referrer=...
            if (line.startsWith("#EXTVLCOPT:", ignoreCase = true)) {
                val kv = line.substringAfter(":").trim()
                val k = kv.substringBefore("=").trim().lowercase()
                val v = kv.substringAfter("=", "").trim()
                when (k) {
                    "http-user-agent" -> pendingUserAgent = v
                    "http-referrer", "http-referer" -> pendingReferer = v
                }
                continue
            }

            // Support Kodi / TiviMate #KODIPROP Widevine / ClearKey / PlayReady DRM tags!
            if (line.startsWith("#KODIPROP:", ignoreCase = true)) {
                val kv = line.substringAfter(":").trim()
                val k = kv.substringBefore("=").trim().lowercase()
                val v = kv.substringAfter("=", "").trim()
                when {
                    k.endsWith("license_type") -> {
                        pendingDrmScheme = when {
                            v.contains("widevine", true) -> "widevine"
                            v.contains("clearkey", true) -> "clearkey"
                            v.contains("playready", true) -> "playready"
                            else -> v.lowercase()
                        }
                    }
                    k.endsWith("license_key") -> {
                        val parts = v.split("|")
                        pendingDrmLicenseUrl = parts.firstOrNull()?.trim() ?: ""
                        for (p in parts.drop(1)) {
                            for (sub in p.split("&")) {
                                val hk = sub.substringBefore("=").trim().lowercase()
                                val hv = sub.substringAfter("=", "").trim()
                                if (hk == "user-agent" && hv.isNotEmpty()) {
                                    pendingDrmUserAgent = hv
                                }
                            }
                        }
                    }
                    k.endsWith("stream_headers") -> {
                        for (sub in v.split("&")) {
                            val hk = sub.substringBefore("=").trim().lowercase()
                            val hv = sub.substringAfter("=", "").trim()
                            if (hk == "user-agent" && hv.isNotEmpty()) pendingUserAgent = hv
                            if ((hk == "referer" || hk == "referrer") && hv.isNotEmpty()) pendingReferer = hv
                        }
                    }
                }
                continue
            }

            if (line.startsWith("#")) continue

            if (line.startsWith("http://", true) ||
                line.startsWith("https://", true) ||
                line.startsWith("rtmp://", true) ||
                line.startsWith("rtsp://", true) ||
                line.startsWith("udp://", true) ||
                line.startsWith("mms://", true)
            ) {
                // Parse inline pipe options like: https://api.viulk.xyz/api/m3u/Ch001.mpd|User-Agent=viu&Referer=...
                val cleanStreamUrl: String
                if (line.contains("|")) {
                    cleanStreamUrl = line.substringBefore("|").trim()
                    val optsPart = line.substringAfter("|").trim()
                    for (pair in optsPart.split("&", "|")) {
                        val ok = pair.substringBefore("=").trim().lowercase()
                        val ov = pair.substringAfter("=", "").trim()
                        if (ok == "user-agent" && ov.isNotEmpty()) pendingUserAgent = ov
                        if ((ok == "referer" || ok == "referrer") && ov.isNotEmpty()) pendingReferer = ov
                    }
                } else {
                    cleanStreamUrl = line
                }

                val name = pendingTitle.ifBlank {
                    pendingAttrs["tvg-name"]?.takeIf { it.isNotBlank() } ?: "Channel ${channels.size + 1}"
                }
                val logo = pendingAttrs["tvg-logo"] ?: ""
                val rawGroup = pendingAttrs["group-title"]?.takeIf { it.isNotBlank() }
                    ?: pendingExtGrp.ifBlank { "General" }
                val normalizedGroup = normalizeCategoryGroup(rawGroup)
                val radioAttr = pendingAttrs["radio"]?.let { it.equals("true", true) || it == "1" } ?: false

                val category = guessCategory(name, normalizedGroup, cleanStreamUrl, radioAttr)
                val stableId = UUID.nameUUIDFromBytes("$name|$cleanStreamUrl".toByteArray()).toString()

                channels.add(
                    ChannelItem(
                        id = stableId,
                        name = name,
                        streamUrl = cleanStreamUrl,
                        logoUrl = logo,
                        group = normalizedGroup,
                        category = category,
                        userAgent = pendingUserAgent,
                        referer = pendingReferer,
                        drmScheme = pendingDrmScheme,
                        drmLicenseUrl = pendingDrmLicenseUrl,
                        drmUserAgent = pendingDrmUserAgent
                    )
                )

                pendingAttrs = emptyMap()
                pendingTitle = ""
                pendingExtGrp = ""
                pendingUserAgent = ""
                pendingReferer = ""
                pendingDrmScheme = ""
                pendingDrmLicenseUrl = ""
                pendingDrmUserAgent = ""
            }
        }

        return channels to discoveredEpg
    }

    fun normalizeCategoryGroup(rawGroup: String): String {
        val first = rawGroup.split(";").firstOrNull()?.trim().orEmpty()
        if (first.isEmpty()) return "General"
        return when (first.lowercase()) {
            "sri lanka tv", "sri lanka", "local", "sinhala" -> "Local"
            "sri lanka radio", "live radio", "radio" -> "Radio"
            "kids", "cartoon", "cartoons", "children" -> "Kids & Cartoon"
            "sport", "sports" -> "Sports"
            "religeon", "religious", "buddhist" -> "Religious"
            else -> first
        }
    }

    private fun extractAttributes(line: String): Map<String, String> {
        val map = mutableMapOf<String, String>()
        for (match in attrRegex.findAll(line)) {
            map[match.groupValues[1].lowercase()] = match.groupValues[2]
        }
        return map
    }

    fun guessCategory(name: String, group: String, url: String, explicitRadio: Boolean): MediaCategory {
        if (explicitRadio) return MediaCategory.RADIO
        val lowerUrl = url.lowercase()
        if (lowerUrl.endsWith(".mp3") || lowerUrl.endsWith(".aac") || lowerUrl.endsWith(".ogg") || lowerUrl.contains("somafm")) {
            return MediaCategory.RADIO
        }
        val combined = "$name $group".lowercase()
        if (radioKeywords.any { combined.contains(it) } && !combined.contains("tv")) {
            return MediaCategory.RADIO
        }
        return MediaCategory.TV
    }
}
