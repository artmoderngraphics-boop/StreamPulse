package com.asa.streampulse.model

enum class MediaCategory {
    TV, RADIO
}

data class ChannelItem(
    val id: String,
    val name: String,
    val streamUrl: String,
    val logoUrl: String = "",
    val group: String = "General",
    val category: MediaCategory = MediaCategory.TV,
    val userAgent: String = "",
    val referer: String = "",
    val drmScheme: String = "",       // e.g. "widevine", "clearkey", "playready"
    val drmLicenseUrl: String = "",
    val drmUserAgent: String = "",
    var isFavorite: Boolean = false
) {
    val initials: String
        get() {
            val clean = name.trim()
            if (clean.isEmpty()) return "TV"
            val parts = clean.split(Regex("\\s+"))
            return if (parts.size >= 2) {
                "${parts[0].first().uppercaseChar()}${parts[1].first().uppercaseChar()}"
            } else {
                clean.take(2).uppercase()
            }
        }
}

data class ScheduleItem(
    val id: String,
    val title: String,
    val channelId: String,
    val channelName: String,
    val streamUrl: String,
    val startHour: Int,
    val startMinute: Int,
    val endHour: Int,
    val endMinute: Int,
    val targetMini: Boolean = false,
    val priority: Int = 5,
    var enabled: Boolean = true
) {
    val timeDisplay: String
        get() = String.format("%02d:%02d - %02d:%02d", startHour, startMinute, endHour, endMinute)
}

data class FirebaseConfigResult(
    val channels: List<ChannelItem>,
    val epgUrl: String = "",
    val announcement: String = "",
    val remoteAdminPinHash: String = ""
)
