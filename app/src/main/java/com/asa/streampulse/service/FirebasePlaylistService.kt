package com.asa.streampulse.service

import com.asa.streampulse.model.ChannelItem
import com.asa.streampulse.model.FirebaseConfigResult
import com.asa.streampulse.model.MediaCategory
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.util.UUID

object FirebasePlaylistService {

    const val DEFAULT_FIREBASE_URL = "https://asa-stream-pulse-default-rtdb.asia-southeast1.firebasedatabase.app/.json"

    suspend fun fetchCentralPlaylist(configuredUrl: String): FirebaseConfigResult = withContext(Dispatchers.IO) {
        val rawTarget = configuredUrl.trim().ifEmpty { DEFAULT_FIREBASE_URL.trim() }
        if (rawTarget.isEmpty()) {
            return@withContext FirebaseConfigResult(channels = getStarterFallbackChannels())
        }

        val normalizedUrl = normalizeFirebaseUrl(rawTarget)
        val payload = M3uParser.downloadText(normalizedUrl).trim()

        // Case 1: Raw M3U / M3U8 text directly stored in Firebase Storage or string node
        if (payload.startsWith("#EXTM3U", ignoreCase = true) || payload.contains("#EXTINF:", ignoreCase = true)) {
            val (parsed, epg) = M3uParser.parseM3uContent(payload)
            return@withContext FirebaseConfigResult(channels = parsed, epgUrl = epg)
        }

        // Case 2: JSON string literal returned by a single Firebase RTDB key (e.g., "https://.../list.m3u")
        if (payload.startsWith("\"") && payload.endsWith("\"")) {
            val unquoted = JSONObject("{\"v\":$payload}").optString("v", "").trim()
            if (unquoted.startsWith("#EXTM3U", true) || unquoted.contains("#EXTINF:", true)) {
                val (parsed, epg) = M3uParser.parseM3uContent(unquoted)
                return@withContext FirebaseConfigResult(channels = parsed, epgUrl = epg)
            } else if (unquoted.startsWith("http://", true) || unquoted.startsWith("https://", true)) {
                val m3uBody = M3uParser.downloadText(unquoted)
                val (parsed, epg) = M3uParser.parseM3uContent(m3uBody)
                return@withContext FirebaseConfigResult(channels = parsed, epgUrl = epg)
            }
        }

        // Case 3: Firebase Realtime Database JSON Object
        if (payload.startsWith("{")) {
            val json = JSONObject(payload)
            val announcement = json.optString("announcement", "")
            var epgUrl = json.optString("epgUrl", "")
            val remotePinHash = json.optString("adminPinSha256", "")

            val combinedChannels = mutableListOf<ChannelItem>()

            // 3a. Structured JSON channels array FIRST (your primary channels in Firebase!)
            val chArray = json.optJSONArray("channels")
            if (chArray != null) {
                combinedChannels.addAll(parseJsonChannelsArray(chArray))
            } else {
                // Also support Firebase object-map style {"channels": {"ch1": {...}, "ch2": {...}}}
                val chObj = json.optJSONObject("channels")
                if (chObj != null) {
                    val tempArr = JSONArray()
                    val keys = chObj.keys()
                    while (keys.hasNext()) {
                        val k = keys.next()
                        chObj.optJSONObject(k)?.let { tempArr.put(it) }
                    }
                    combinedChannels.addAll(parseJsonChannelsArray(tempArr))
                }
            }

            // 3b. Inline M3U content inside JSON {"m3uContent": "#EXTM3U\n..."}
            val inlineM3u = json.optString("m3uContent", "").ifBlank { json.optString("m3u", "") }
            if (inlineM3u.contains("#EXTINF", ignoreCase = true)) {
                val (parsed, discoveredEpg) = M3uParser.parseM3uContent(inlineM3u)
                combinedChannels.addAll(parsed)
                if (epgUrl.isBlank()) epgUrl = discoveredEpg
            }

            // 3c. Remote M3U link(s) wrapped in runCatching so a slow/blocked ISP M3U link NEVER breaks Firebase sync!
            val singleM3uUrl = json.optString("m3uUrl", "").ifBlank { json.optString("playlistUrl", "") }.trim()
            if (singleM3uUrl.startsWith("http", ignoreCase = true)) {
                runCatching {
                    val m3uText = M3uParser.downloadText(singleM3uUrl)
                    val (parsed, discoveredEpg) = M3uParser.parseM3uContent(m3uText)
                    combinedChannels.addAll(parsed)
                    if (epgUrl.isBlank()) epgUrl = discoveredEpg
                }
            }

            val multiUrls = json.optJSONArray("m3uUrls")
            if (multiUrls != null) {
                for (i in 0 until multiUrls.length()) {
                    val u = multiUrls.optString(i, "").trim()
                    if (u.startsWith("http", ignoreCase = true)) {
                        runCatching {
                            val (parsed, _) = M3uParser.parseM3uContent(M3uParser.downloadText(u))
                            combinedChannels.addAll(parsed)
                        }
                    }
                }
            }

            return@withContext FirebaseConfigResult(
                channels = combinedChannels.distinctBy { "${it.name.lowercase()}|${it.streamUrl}" },
                epgUrl = epgUrl,
                announcement = announcement,
                remoteAdminPinHash = remotePinHash
            )
        }

        // Case 4: Root JSON Array of channels
        if (payload.startsWith("[")) {
            val arr = JSONArray(payload)
            return@withContext FirebaseConfigResult(channels = parseJsonChannelsArray(arr))
        }

        FirebaseConfigResult(channels = emptyList())
    }

    fun normalizeFirebaseUrl(url: String): String {
        val clean = url.trim()
        // Auto-convert if Admin accidentally pasted https://console.firebase.google.com/project/<proj>/database/<db-name>/data...
        if (clean.contains("console.firebase.google.com", ignoreCase = true) && clean.contains("/database/", ignoreCase = true)) {
            val dbName = clean.substringAfter("/database/").substringBefore("/").trim()
            if (dbName.isNotEmpty()) {
                return if (dbName == "asa-stream-pulse-default-rtdb") {
                    DEFAULT_FIREBASE_URL
                } else {
                    "https://$dbName.firebaseio.com/.json"
                }
            }
        }
        if ((clean.contains("firebaseio.com", true) || clean.contains("firebasedatabase.app", true)) &&
            !clean.substringBefore("?").endsWith(".json", true)
        ) {
            val base = clean.substringBefore("?").trimEnd('/')
            val query = clean.substringAfter("?", "")
            return if (query.isEmpty()) "$base/.json" else "$base/.json?$query"
        }
        return clean
    }

    private fun sanitizeStreamUrl(rawUrl: String): String {
        val u = rawUrl.trim()
        // Auto-heal common typo like "ttps://..." -> "https://..."
        if (u.startsWith("ttps://", ignoreCase = true)) return "h$u"
        if (u.startsWith("ttp://", ignoreCase = true)) return "h$u"
        return u
    }

    private fun parseJsonChannelsArray(arr: JSONArray): List<ChannelItem> {
        val list = mutableListOf<ChannelItem>()
        for (i in 0 until arr.length()) {
            val obj = arr.optJSONObject(i) ?: continue
            val name = obj.optString("name", "").trim()
            val rawUrl = obj.optString("url", "").ifBlank { obj.optString("streamUrl", "") }
            val cleanRaw = sanitizeStreamUrl(rawUrl)
            val url = if (cleanRaw.contains("|")) cleanRaw.substringBefore("|").trim() else cleanRaw
            if (name.isEmpty() || url.isEmpty()) continue
            var ua = obj.optString("userAgent", "")
            if (cleanRaw.contains("|")) {
                for (pair in cleanRaw.substringAfter("|").split("&", "|")) {
                    if (pair.substringBefore("=").trim().equals("user-agent", true)) {
                        ua = pair.substringAfter("=", "").trim()
                    }
                }
            }
            val logo = obj.optString("logo", "").ifBlank { obj.optString("logoUrl", "") }
            val group = M3uParser.normalizeCategoryGroup(obj.optString("group", "General"))
            val typeStr = obj.optString("type", "").ifBlank { obj.optString("category", "") }
            val isRadio = typeStr.equals("radio", ignoreCase = true)

            list.add(
                ChannelItem(
                    id = UUID.nameUUIDFromBytes("$name|$url".toByteArray()).toString(),
                    name = name,
                    streamUrl = url,
                    logoUrl = logo,
                    group = group,
                    category = M3uParser.guessCategory(name, group, url, isRadio),
                    userAgent = ua,
                    drmScheme = obj.optString("drmScheme", ""),
                    drmLicenseUrl = obj.optString("drmLicenseUrl", ""),
                    drmUserAgent = obj.optString("drmUserAgent", "")
                )
            )
        }
        return list
    }

    fun getStarterFallbackChannels(): List<ChannelItem> = listOf(
        ChannelItem(
            id = "sample-dw",
            name = "DW English HD",
            streamUrl = "https://dwamdstream102.akamaized.net/hls/live/2015525/dwstream102/index.m3u8",
            group = "News",
            category = MediaCategory.TV
        ),
        ChannelItem(
            id = "sample-redbull",
            name = "Red Bull TV HD",
            streamUrl = "https://rbmn-live.akamaized.net/hls/live/590964/BoRB-AT/master.m3u8",
            group = "Sports",
            category = MediaCategory.TV
        ),
        ChannelItem(
            id = "sample-radio-groove",
            name = "SomaFM Groove Salad",
            streamUrl = "https://ice2.somafm.com/groovesalad-128-mp3",
            group = "Live Radio",
            category = MediaCategory.RADIO
        )
    )
}
