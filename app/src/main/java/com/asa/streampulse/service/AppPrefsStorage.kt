package com.asa.streampulse.service

import android.content.Context
import com.asa.streampulse.model.ChannelItem
import com.asa.streampulse.model.MediaCategory
import com.asa.streampulse.model.ScheduleItem
import org.json.JSONArray
import org.json.JSONObject
import java.security.MessageDigest

class AppPrefsStorage(context: Context) {

    private val prefs = context.getSharedPreferences("asa_streampulse_prefs", Context.MODE_PRIVATE)

    companion object {
        // Default Admin PIN is "2580" (stored as SHA-256 hash so plaintext password isn't exposed in prefs)
        private const val DEFAULT_PIN = "2580"

        fun sha256(input: String): String {
            val bytes = MessageDigest.getInstance("SHA-256").digest(input.trim().toByteArray(Charsets.UTF_8))
            return bytes.joinToString("") { "%02x".format(it) }
        }
    }

    var firebaseConfigUrl: String
        get() = prefs.getString("firebase_config_url", FirebasePlaylistService.DEFAULT_FIREBASE_URL) ?: ""
        set(value) = prefs.edit().putString("firebase_config_url", value.trim()).apply()

    var lastMainChannelId: String
        get() = prefs.getString("last_main_channel_id", "") ?: ""
        set(value) = prefs.edit().putString("last_main_channel_id", value).apply()

    var lastMiniChannelId: String
        get() = prefs.getString("last_mini_channel_id", "") ?: ""
        set(value) = prefs.edit().putString("last_mini_channel_id", value).apply()

    var forceVlcAlways: Boolean
        get() = prefs.getBoolean("force_vlc_always", false)
        set(value) = prefs.edit().putBoolean("force_vlc_always", value).apply()

    var autoReconnect: Boolean
        get() = prefs.getBoolean("auto_reconnect", true)
        set(value) = prefs.edit().putBoolean("auto_reconnect", value).apply()

    var mainVolumePercent: Int
        get() = prefs.getInt("main_vol", 100)
        set(value) = prefs.edit().putInt("main_vol", value.coerceIn(0, 100)).apply()

    var miniMuted: Boolean
        get() = prefs.getBoolean("mini_muted", true)
        set(value) = prefs.edit().putBoolean("mini_muted", value).apply()

    fun verifyAdminPassword(entered: String, optionalRemoteHash: String = ""): Boolean {
        val enteredHash = sha256(entered)
        if (optionalRemoteHash.isNotBlank() && enteredHash.equals(optionalRemoteHash, ignoreCase = true)) {
            return true
        }
        val savedHash = prefs.getString("admin_pin_hash", null) ?: sha256(DEFAULT_PIN)
        return enteredHash.equals(savedHash, ignoreCase = true)
    }

    fun updateAdminPassword(newPassword: String) {
        prefs.edit().putString("admin_pin_hash", sha256(newPassword)).apply()
    }

    fun getFavoriteIds(): Set<String> {
        return prefs.getStringSet("favorite_ids", emptySet()) ?: emptySet()
    }

    fun toggleFavorite(channelId: String): Boolean {
        val current = getFavoriteIds().toMutableSet()
        val nowFav = if (current.contains(channelId)) {
            current.remove(channelId)
            false
        } else {
            current.add(channelId)
            true
        }
        prefs.edit().putStringSet("favorite_ids", current).apply()
        return nowFav
    }

    fun cacheChannels(channels: List<ChannelItem>) {
        val arr = JSONArray()
        for (c in channels) {
            arr.put(
                JSONObject().apply {
                    put("id", c.id)
                    put("name", c.name)
                    put("url", c.streamUrl)
                    put("logo", c.logoUrl)
                    put("group", c.group)
                    put("cat", c.category.name)
                    put("ua", c.userAgent)
                    put("ref", c.referer)
                    put("drmS", c.drmScheme)
                    put("drmL", c.drmLicenseUrl)
                    put("drmU", c.drmUserAgent)
                }
            )
        }
        prefs.edit().putString("cached_channels_json", arr.toString()).apply()
    }

    fun loadCachedChannels(): List<ChannelItem> {
        val raw = prefs.getString("cached_channels_json", null) ?: return emptyList()
        return runCatching {
            val favs = getFavoriteIds()
            val arr = JSONArray(raw)
            val list = mutableListOf<ChannelItem>()
            for (i in 0 until arr.length()) {
                val o = arr.getJSONObject(i)
                val id = o.getString("id")
                list.add(
                    ChannelItem(
                        id = id,
                        name = o.getString("name"),
                        streamUrl = o.getString("url"),
                        logoUrl = o.optString("logo", ""),
                        group = o.optString("group", "General"),
                        category = if (o.optString("cat") == "RADIO") MediaCategory.RADIO else MediaCategory.TV,
                        userAgent = o.optString("ua", ""),
                        referer = o.optString("ref", ""),
                        drmScheme = o.optString("drmS", ""),
                        drmLicenseUrl = o.optString("drmL", ""),
                        drmUserAgent = o.optString("drmU", ""),
                        isFavorite = favs.contains(id)
                    )
                )
            }
            list
        }.getOrDefault(emptyList())
    }

    fun clearCachedChannels() {
        prefs.edit().remove("cached_channels_json").apply()
    }

    fun saveSchedules(list: List<ScheduleItem>) {
        val arr = JSONArray()
        for (s in list) {
            arr.put(
                JSONObject().apply {
                    put("id", s.id)
                    put("title", s.title)
                    put("channelId", s.channelId)
                    put("channelName", s.channelName)
                    put("streamUrl", s.streamUrl)
                    put("sh", s.startHour)
                    put("sm", s.startMinute)
                    put("eh", s.endHour)
                    put("em", s.endMinute)
                    put("mini", s.targetMini)
                    put("prio", s.priority)
                    put("en", s.enabled)
                }
            )
        }
        prefs.edit().putString("schedules_json", arr.toString()).apply()
    }

    fun loadSchedules(): MutableList<ScheduleItem> {
        val raw = prefs.getString("schedules_json", null) ?: return mutableListOf()
        return runCatching {
            val arr = JSONArray(raw)
            val list = mutableListOf<ScheduleItem>()
            for (i in 0 until arr.length()) {
                val o = arr.getJSONObject(i)
                list.add(
                    ScheduleItem(
                        id = o.getString("id"),
                        title = o.getString("title"),
                        channelId = o.getString("channelId"),
                        channelName = o.getString("channelName"),
                        streamUrl = o.getString("streamUrl"),
                        startHour = o.getInt("sh"),
                        startMinute = o.getInt("sm"),
                        endHour = o.getInt("eh"),
                        endMinute = o.getInt("em"),
                        targetMini = o.optBoolean("mini", false),
                        priority = o.optInt("prio", 5),
                        enabled = o.optBoolean("en", true)
                    )
                )
            }
            list
        }.getOrDefault(mutableListOf())
    }
}
