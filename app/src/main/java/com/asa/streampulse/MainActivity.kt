package com.asa.streampulse

import android.app.PictureInPictureParams
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.text.Editable
import android.text.TextWatcher
import android.util.Rational
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import android.view.WindowInsets
import android.view.WindowInsetsController
import android.widget.AdapterView
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.CheckBox
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.Spinner
import android.widget.TextView
import android.widget.Toast
import androidx.appcompat.app.AlertDialog
import androidx.appcompat.app.AppCompatActivity
import androidx.lifecycle.lifecycleScope
import androidx.media3.ui.PlayerView
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import com.asa.streampulse.model.ChannelItem
import com.asa.streampulse.model.MediaCategory
import com.asa.streampulse.model.ScheduleItem
import com.asa.streampulse.player.DualStreamController
import com.asa.streampulse.service.AppPrefsStorage
import com.asa.streampulse.service.FirebasePlaylistService
import com.asa.streampulse.ui.ChannelAdapter
import com.asa.streampulse.ui.RadioEqualizerView
import kotlinx.coroutines.launch
import org.videolan.libvlc.util.VLCVideoLayout
import java.util.Calendar
import java.util.UUID

class MainActivity : AppCompatActivity() {

    private lateinit var storage: AppPrefsStorage
    private lateinit var mainController: DualStreamController
    private lateinit var miniController: DualStreamController
    private lateinit var channelAdapter: ChannelAdapter

    // Views
    private lateinit var topHudBar: LinearLayout
    private lateinit var rightChannelDrawer: LinearLayout
    private lateinit var bottomTransportBar: LinearLayout
    private lateinit var asaCornerWatermark: ImageView
    private lateinit var idleOverlay: LinearLayout
    private lateinit var idleHeadlineText: TextView
    private lateinit var idleSubText: TextView
    private lateinit var radioStageOverlay: LinearLayout
    private lateinit var radioTitleText: TextView
    private lateinit var radioSubText: TextView
    private lateinit var radioEqualizerView: RadioEqualizerView
    private lateinit var cloudSyncBadgeText: TextView

    private lateinit var miniPipCard: LinearLayout
    private lateinit var miniHeaderDragBar: LinearLayout
    private lateinit var miniTitleText: TextView
    private lateinit var miniMuteBtn: TextView

    private lateinit var searchChannelsInput: EditText
    private lateinit var groupSpinner: Spinner
    private lateinit var categoryChipsContainer: LinearLayout
    private lateinit var channelCountBadge: TextView
    private lateinit var channelsRecyclerView: RecyclerView

    private lateinit var tabAllBtn: Button
    private lateinit var tabTvBtn: Button
    private lateinit var tabRadioBtn: Button
    private lateinit var tabFavBtn: Button

    private lateinit var nowPlayingTitleText: TextView
    private lateinit var nowPlayingStatusText: TextView
    private lateinit var engineBadgeText: TextView
    private lateinit var btnPauseCh: Button
    private lateinit var btnMuteMain: Button

    // State
    private val allChannels = mutableListOf<ChannelItem>()
    private val filteredChannels = mutableListOf<ChannelItem>()
    private val schedules = mutableListOf<ScheduleItem>()
    private var activeTabFilter = "ALL" // ALL, TV, RADIO, FAV
    private var activeGroupFilter = "All Groups"
    private var remoteAdminPinHash = ""
    private var miniLargeMode = false
    private var hudVisible = true
    private var hasActivePlayback = false
    private var activeScheduledId: String? = null

    private val uiHandler = Handler(Looper.getMainLooper())
    private val autoHideRunnable = Runnable { hideHudSmoothly() }
    private val scheduleTickRunnable = object : Runnable {
        override fun run() {
            evaluateSchedules()
            uiHandler.postDelayed(this, 10000L)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)
        enableImmersiveFullscreen()

        storage = AppPrefsStorage(this)
        schedules.addAll(storage.loadSchedules())

        bindViews()
        setupPlayers()
        setupChannelDrawer()
        setupDraggableMiniPip()
        setupButtons()

        // Load cached channels first for instant startup, then check Firebase immediately!
        val cached = storage.loadCachedChannels()
        if (cached.isNotEmpty()) {
            allChannels.addAll(cached)
            refreshGroupSpinnerAndFilter()
        }

        syncPlaylistFromFirebase(isInitialBoot = true)
        uiHandler.postDelayed(scheduleTickRunnable, 5000L)
    }

    private fun enableImmersiveFullscreen() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            window.insetsController?.let {
                it.hide(WindowInsets.Type.statusBars() or WindowInsets.Type.navigationBars())
                it.systemBarsBehavior = WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            }
        } else {
            @Suppress("DEPRECATION")
            window.decorView.systemUiVisibility = (
                View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
                    or View.SYSTEM_UI_FLAG_FULLSCREEN
                    or View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
                    or View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
                    or View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION
                )
        }
    }

    private fun bindViews() {
        topHudBar = findViewById(R.id.topHudBar)
        rightChannelDrawer = findViewById(R.id.rightChannelDrawer)
        bottomTransportBar = findViewById(R.id.bottomTransportBar)
        asaCornerWatermark = findViewById(R.id.asaCornerWatermark)
        // Start comfortably above bottom bar while HUD is initially visible
        asaCornerWatermark.translationY = -48f * resources.displayMetrics.density
        idleOverlay = findViewById(R.id.idleOverlay)
        idleHeadlineText = findViewById(R.id.idleHeadlineText)
        idleSubText = findViewById(R.id.idleSubText)
        radioStageOverlay = findViewById(R.id.radioStageOverlay)
        radioTitleText = findViewById(R.id.radioTitleText)
        radioSubText = findViewById(R.id.radioSubText)
        radioEqualizerView = findViewById(R.id.radioEqualizerView)
        cloudSyncBadgeText = findViewById(R.id.cloudSyncBadgeText)

        miniPipCard = findViewById(R.id.miniPipCard)
        miniHeaderDragBar = findViewById(R.id.miniHeaderDragBar)
        miniTitleText = findViewById(R.id.miniTitleText)
        miniMuteBtn = findViewById(R.id.miniMuteBtn)

        searchChannelsInput = findViewById(R.id.searchChannelsInput)
        groupSpinner = findViewById(R.id.groupSpinner)
        categoryChipsContainer = findViewById(R.id.categoryChipsContainer)
        channelCountBadge = findViewById(R.id.channelCountBadge)
        channelsRecyclerView = findViewById(R.id.channelsRecyclerView)

        tabAllBtn = findViewById(R.id.tabAllBtn)
        tabTvBtn = findViewById(R.id.tabTvBtn)
        tabRadioBtn = findViewById(R.id.tabRadioBtn)
        tabFavBtn = findViewById(R.id.tabFavBtn)

        nowPlayingTitleText = findViewById(R.id.nowPlayingTitleText)
        nowPlayingStatusText = findViewById(R.id.nowPlayingStatusText)
        engineBadgeText = findViewById(R.id.engineBadgeText)
        btnPauseCh = findViewById(R.id.btnPauseCh)
        btnMuteMain = findViewById(R.id.btnMuteMain)

        // Tapping video surface toggles Floating Overlay HUD without resizing video!
        findViewById<FrameLayout>(R.id.mainVideoStage).setOnClickListener {
            if (hudVisible && hasActivePlayback) {
                hideHudSmoothly()
            } else {
                revealHudAndScheduleAutoHide()
            }
        }
    }

    private fun setupPlayers() {
        val mainExo = findViewById<PlayerView>(R.id.mainExoView)
        val mainVlc = findViewById<VLCVideoLayout>(R.id.mainVlcLayout)
        val miniExo = findViewById<PlayerView>(R.id.miniExoView)
        val miniVlc = findViewById<VLCVideoLayout>(R.id.miniVlcLayout)

        mainController = DualStreamController(this, mainExo, mainVlc, isMiniInstance = false).apply {
            forceVlcAlways = storage.forceVlcAlways
            autoReconnect = storage.autoReconnect
            setVolume(storage.mainVolumePercent)
            setMutedState(false)

            onStatusChanged = { msg -> nowPlayingStatusText.text = msg }
            onEngineChanged = { eng -> engineBadgeText.text = eng }
            onNowPlayingMeta = { meta ->
                nowPlayingStatusText.text = "♪ $meta"
                if (activeChannel?.category == MediaCategory.RADIO) {
                    radioSubText.text = "♪ $meta"
                }
            }
            onPlaybackStarted = {
                hasActivePlayback = true
                if (activeChannel?.category == MediaCategory.RADIO) {
                    radioEqualizerView.setPlaying(true)
                }
                scheduleAutoHide(3200L)
            }
        }

        miniController = DualStreamController(this, miniExo, miniVlc, isMiniInstance = true).apply {
            forceVlcAlways = true
            autoReconnect = storage.autoReconnect
            setVolume(65)
            setMutedState(storage.miniMuted)
        }
        updateMiniMuteLabel()
    }

    private fun setupChannelDrawer() {
        channelAdapter = ChannelAdapter(
            onPlayMain = { ch -> playOnMain(ch) },
            onPlayMini = { ch -> playOnMini(ch, startMuted = true) },
            onToggleFav = { ch ->
                ch.isFavorite = storage.toggleFavorite(ch.id)
                applyChannelFilters()
            }
        )
        channelsRecyclerView.layoutManager = LinearLayoutManager(this)
        channelsRecyclerView.adapter = channelAdapter

        searchChannelsInput.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
            override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {
                revealHudAndScheduleAutoHide(5000L)
                applyChannelFilters()
            }
            override fun afterTextChanged(s: Editable?) {}
        })

        tabAllBtn.setOnClickListener { setCategoryTab("ALL") }
        tabTvBtn.setOnClickListener { setCategoryTab("TV") }
        tabRadioBtn.setOnClickListener { setCategoryTab("RADIO") }
        tabFavBtn.setOnClickListener { setCategoryTab("FAV") }
    }

    private fun setCategoryTab(tab: String) {
        activeTabFilter = tab
        val buttons = mapOf("ALL" to tabAllBtn, "TV" to tabTvBtn, "RADIO" to tabRadioBtn, "FAV" to tabFavBtn)
        for ((key, btn) in buttons) {
            btn.setBackgroundResource(if (key == tab) R.drawable.bg_primary_button else R.drawable.bg_tv_button)
        }
        revealHudAndScheduleAutoHide()
        applyChannelFilters()
    }

    private fun setupDraggableMiniPip() {
        var dX = 0f
        var dY = 0f
        miniHeaderDragBar.setOnTouchListener { _, event ->
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    dX = miniPipCard.x - event.rawX
                    dY = miniPipCard.y - event.rawY
                    true
                }
                MotionEvent.ACTION_MOVE -> {
                    val maxX = (window.decorView.width - miniPipCard.width).coerceAtLeast(0).toFloat()
                    val maxY = (window.decorView.height - miniPipCard.height).coerceAtLeast(0).toFloat()
                    miniPipCard.x = (event.rawX + dX).coerceIn(0f, maxX)
                    miniPipCard.y = (event.rawY + dY).coerceIn(0f, maxY)
                    true
                }
                else -> false
            }
        }

        miniMuteBtn.setOnClickListener {
            val nextMute = !miniController.muted
            miniController.setMutedState(nextMute)
            storage.miniMuted = nextMute
            updateMiniMuteLabel()
        }

        findViewById<TextView>(R.id.miniSwapBtn).setOnClickListener { swapMainAndMini() }

        findViewById<TextView>(R.id.miniSizeBtn).setOnClickListener {
            miniLargeMode = !miniLargeMode
            val density = resources.displayMetrics.density
            val lp = miniPipCard.layoutParams
            lp.width = ((if (miniLargeMode) 350 else 250) * density).toInt()
            lp.height = ((if (miniLargeMode) 225 else 168) * density).toInt()
            miniPipCard.layoutParams = lp
        }

        findViewById<TextView>(R.id.miniCloseBtn).setOnClickListener {
            miniController.stop()
            miniPipCard.visibility = View.GONE
        }
    }

    private fun updateMiniMuteLabel() {
        val chName = miniController.activeChannel?.name ?: "Mini TV"
        miniMuteBtn.text = if (miniController.muted) "🔇" else "🔊"
        miniTitleText.text = if (miniController.muted) "$chName • MUTED" else chName
    }

    private fun setupButtons() {
        findViewById<Button>(R.id.btnRefreshCloud).setOnClickListener {
            syncPlaylistFromFirebase(isInitialBoot = false)
        }
        findViewById<Button>(R.id.btnOpenSchedule).setOnClickListener {
            showSchedulerDialog()
        }
        findViewById<Button>(R.id.btnOpenEpg).setOnClickListener {
            showEpgSummaryDialog()
        }
        findViewById<Button>(R.id.btnToggleMiniTv).setOnClickListener {
            toggleMiniTvOverlay()
        }
        findViewById<Button>(R.id.btnAdminSettings).setOnClickListener {
            promptAdminPinDialog()
        }

        findViewById<Button>(R.id.btnPrevCh).setOnClickListener { stepChannel(-1) }
        findViewById<Button>(R.id.btnNextCh).setOnClickListener { stepChannel(+1) }
        btnPauseCh.setOnClickListener {
            val paused = mainController.togglePause()
            btnPauseCh.text = if (paused) "▶ Play" else "⏸ Pause"
            radioEqualizerView.setPlaying(!paused && mainController.activeChannel?.category == MediaCategory.RADIO)
        }
        findViewById<Button>(R.id.btnSwapMainMini).setOnClickListener { swapMainAndMini() }
        findViewById<Button>(R.id.btnForceVlc).setOnClickListener { mainController.forceSwitchToVlc() }

        btnMuteMain.setOnClickListener {
            val nextMute = !mainController.muted
            mainController.setMutedState(nextMute)
            btnMuteMain.text = if (nextMute) "🔇" else "🔊"
        }

        findViewById<Button>(R.id.btnSystemPip).setOnClickListener {
            enterAndroidSystemPip()
        }
    }

    // ==================== FIREBASE CLOUD SYNC ON APP LAUNCH ====================
    private fun syncPlaylistFromFirebase(isInitialBoot: Boolean) {
        val savedUrl = storage.firebaseConfigUrl.trim()
        val effectiveUrl = savedUrl.ifEmpty { FirebasePlaylistService.DEFAULT_FIREBASE_URL }
        cloudSyncBadgeText.text = "Syncing Firebase..."
        idleSubText.text = "Connecting to Firebase Realtime Database..."

        lifecycleScope.launch {
            runCatching {
                val result = FirebasePlaylistService.fetchCentralPlaylist(effectiveUrl)
                if (result.remoteAdminPinHash.isNotBlank()) {
                    remoteAdminPinHash = result.remoteAdminPinHash
                }
                if (result.channels.isNotEmpty()) {
                    val favIds = storage.getFavoriteIds()
                    result.channels.forEach { it.isFavorite = favIds.contains(it.id) }

                    allChannels.clear()
                    allChannels.addAll(result.channels)
                    storage.cacheChannels(result.channels)
                    refreshGroupSpinnerAndFilter()

                    cloudSyncBadgeText.text = "Firebase Synced • ${allChannels.size} Channels ✅"

                    if (result.announcement.isNotBlank()) {
                        Toast.makeText(this@MainActivity, result.announcement, Toast.LENGTH_LONG).show()
                    }

                    if (isInitialBoot && !hasActivePlayback) {
                        val lastId = storage.lastMainChannelId
                        val autoStartCh = allChannels.firstOrNull { it.id == lastId } ?: allChannels.first()
                        idleHeadlineText.text = "✅ ${allChannels.size} Channels Loaded from Firebase!"
                        idleSubText.text = "Starting ${autoStartCh.name}..."
                        // Auto-play first/last channel immediately so user never wonders if sync finished!
                        playOnMain(autoStartCh)
                    } else if (!isInitialBoot) {
                        idleHeadlineText.text = "✅ ${allChannels.size} Channels Synced!"
                        idleSubText.text = "Tap any channel on the right to start watching."
                        Toast.makeText(this@MainActivity, "✅ Loaded ${allChannels.size} channels from Firebase!", Toast.LENGTH_SHORT).show()
                    }
                } else if (allChannels.isEmpty()) {
                    cloudSyncBadgeText.text = "Firebase Empty (0 channels)"
                    idleSubText.text = "Firebase returned 0 channels. Check Firebase Realtime Database JSON."
                }
            }.onFailure { err ->
                val reason = err.localizedMessage ?: err.javaClass.simpleName
                cloudSyncBadgeText.text = "Sync Error: $reason"
                idleHeadlineText.text = "⚠️ Firebase Sync Issue"
                idleSubText.text = "Error: $reason\nTap 🔒 Settings (PIN 2580) to verify Firebase URL."
                Toast.makeText(this@MainActivity, "Firebase Sync Error: $reason", Toast.LENGTH_LONG).show()
                if (isInitialBoot && allChannels.isEmpty()) {
                    allChannels.addAll(FirebasePlaylistService.getStarterFallbackChannels())
                    refreshGroupSpinnerAndFilter()
                }
            }
        }
    }

    private fun refreshGroupSpinnerAndFilter() {
        // Priority order so Local, Sports, Kids & Cartoon, Movies, News, Music, Religious appear right up front!
        val priorityOrder = listOf(
            "Local",
            "Sports",
            "Kids & Cartoon",
            "Movies",
            "News",
            "Music",
            "Religious",
            "Entertainment",
            "English Entertainment",
            "Hindi Entertainment",
            "Tamil Entertainment",
            "Education",
            "Edutainment",
            "Radio"
        )

        val discovered = allChannels.map { it.group.trim() }.filter { it.isNotEmpty() }.distinct()
        val sortedGroups = discovered.sortedWith(
            compareBy<String> { g ->
                val idx = priorityOrder.indexOfFirst { it.equals(g, ignoreCase = true) }
                if (idx >= 0) idx else 999
            }.thenBy { it.lowercase() }
        )

        val allTabs = mutableListOf("All Groups")
        allTabs.addAll(sortedGroups)

        if (allTabs.none { it.equals(activeGroupFilter, ignoreCase = true) }) {
            activeGroupFilter = "All Groups"
        }

        renderCategoryChips(allTabs)
        applyChannelFilters()
    }

    private fun categoryIconFor(group: String): String = when (group.lowercase()) {
        "all groups" -> "🌐 All"
        "local" -> "🇱🇰 Local"
        "sports" -> "🏆 Sports"
        "kids & cartoon", "kids", "cartoon" -> "🧸 Cartoon"
        "movies" -> "🎬 Movies"
        "news" -> "📰 News"
        "music" -> "🎵 Music"
        "religious" -> "☸ Religious"
        "radio" -> "📻 Radio"
        "education", "edutainment" -> "🎓 Edu"
        else -> group
    }

    private fun renderCategoryChips(groups: List<String>) {
        categoryChipsContainer.removeAllViews()
        val density = resources.displayMetrics.density
        val padH = (10 * density).toInt()
        val marginEnd = (5 * density).toInt()
        val chipHeight = (28 * density).toInt()

        for (grp in groups) {
            val selected = grp.equals(activeGroupFilter, ignoreCase = true)
            val chip = Button(this).apply {
                text = categoryIconFor(grp)
                isAllCaps = false
                textSize = 11f
                minWidth = 0
                minimumWidth = 0
                minHeight = 0
                minimumHeight = 0
                setPadding(padH, 0, padH, 0)
                setTextColor(if (selected) 0xFFFFFFFF.toInt() else 0xFFE2E8F0.toInt())
                setBackgroundResource(if (selected) R.drawable.bg_primary_button else R.drawable.bg_tv_button)
                isFocusable = true
                layoutParams = LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.WRAP_CONTENT,
                    chipHeight
                ).apply {
                    rightMargin = marginEnd
                }
                setOnClickListener {
                    activeGroupFilter = grp
                    revealHudAndScheduleAutoHide(5000L)
                    renderCategoryChips(groups)
                    applyChannelFilters()
                }
            }
            categoryChipsContainer.addView(chip)
        }
    }

    private fun applyChannelFilters() {
        val q = searchChannelsInput.text?.toString()?.trim()?.lowercase() ?: ""
        filteredChannels.clear()
        filteredChannels.addAll(
            allChannels.filter { ch ->
                val catOk = when (activeTabFilter) {
                    "TV" -> ch.category == MediaCategory.TV
                    "RADIO" -> ch.category == MediaCategory.RADIO
                    "FAV" -> ch.isFavorite
                    else -> true
                }
                val grpOk = activeGroupFilter == "All Groups" || ch.group.equals(activeGroupFilter, ignoreCase = true)
                val qOk = q.isEmpty() || ch.name.lowercase().contains(q) || ch.group.lowercase().contains(q)
                catOk && grpOk && qOk
            }
        )
        channelAdapter.submitList(filteredChannels.toList())
        channelCountBadge.text = "${filteredChannels.size} channels"
    }

    // ==================== PLAYBACK & DUAL FLOATING MINI TV ====================
    private fun playOnMain(channel: ChannelItem) {
        idleOverlay.visibility = View.GONE
        storage.lastMainChannelId = channel.id
        nowPlayingTitleText.text = channel.name
        btnPauseCh.text = "⏸ Pause"

        if (channel.category == MediaCategory.RADIO) {
            radioStageOverlay.visibility = View.VISIBLE
            radioTitleText.text = channel.name
            radioSubText.text = "${channel.group} • Live Radio"
        } else {
            radioStageOverlay.visibility = View.GONE
            radioEqualizerView.setPlaying(false)
        }

        hasActivePlayback = true
        scheduleAutoHide(2600L)
        mainController.playChannel(channel)
    }

    private fun playOnMini(channel: ChannelItem, startMuted: Boolean = true) {
        miniPipCard.visibility = View.VISIBLE
        if (startMuted) {
            miniController.setMutedState(true)
            storage.miniMuted = true
        }
        storage.lastMiniChannelId = channel.id
        miniController.playChannel(channel, forceVlcOverride = true)
        updateMiniMuteLabel()
    }

    private fun toggleMiniTvOverlay() {
        if (miniPipCard.visibility == View.VISIBLE) {
            miniController.stop()
            miniPipCard.visibility = View.GONE
        } else {
            val target = allChannels.firstOrNull { it.id == storage.lastMiniChannelId }
                ?: filteredChannels.firstOrNull { it.id != mainController.activeChannel?.id }
                ?: allChannels.firstOrNull()
            if (target != null) {
                playOnMini(target, startMuted = true)
            } else {
                Toast.makeText(this, "No channels available for Mini TV.", Toast.LENGTH_SHORT).show()
            }
        }
    }

    private fun swapMainAndMini() {
        val mainCh = mainController.activeChannel
        val miniCh = miniController.activeChannel
        if (mainCh != null && miniCh != null) {
            playOnMain(miniCh)
            playOnMini(mainCh, startMuted = miniController.muted)
        } else if (mainCh != null) {
            mainController.stop()
            playOnMini(mainCh, startMuted = false)
        } else if (miniCh != null) {
            miniController.stop()
            miniPipCard.visibility = View.GONE
            playOnMain(miniCh)
        }
    }

    private fun stepChannel(delta: Int) {
        val list = if (filteredChannels.isNotEmpty()) filteredChannels else allChannels
        if (list.isEmpty()) return
        val curIdx = mainController.activeChannel?.let { cur -> list.indexOfFirst { it.id == cur.id } } ?: 0
        val nextIdx = (curIdx + delta + list.size) % list.size
        playOnMain(list[nextIdx])
    }

    // ==================== ZERO-RESIZE FLOATING OVERLAY HUD ANIMATION ====================
    private fun showHudSmoothly() {
        if (hudVisible) return
        hudVisible = true
        topHudBar.visibility = View.VISIBLE
        rightChannelDrawer.visibility = View.VISIBLE
        bottomTransportBar.visibility = View.VISIBLE

        val liftOffset = -48f * resources.displayMetrics.density
        topHudBar.animate().translationY(0f).alpha(1f).setDuration(200).start()
        rightChannelDrawer.animate().translationX(0f).alpha(1f).setDuration(220).start()
        bottomTransportBar.animate().translationY(0f).alpha(1f).setDuration(200).start()
        asaCornerWatermark.animate().translationY(liftOffset).alpha(0.32f).setDuration(200).start()
    }

    private fun hideHudSmoothly() {
        if (!hudVisible || !hasActivePlayback) return
        if (searchChannelsInput.hasFocus()) return
        hudVisible = false

        topHudBar.animate().translationY(-topHudBar.height.toFloat() - 12f).alpha(0f).setDuration(240).withEndAction {
            if (!hudVisible) topHudBar.visibility = View.GONE
        }.start()

        rightChannelDrawer.animate().translationX(rightChannelDrawer.width.toFloat() + 20f).alpha(0f).setDuration(250).withEndAction {
            if (!hudVisible) rightChannelDrawer.visibility = View.GONE
        }.start()

        bottomTransportBar.animate().translationY(bottomTransportBar.height.toFloat() + 12f).alpha(0f).setDuration(240).withEndAction {
            if (!hudVisible) bottomTransportBar.visibility = View.GONE
        }.start()

        // Glide pure-white watermark neatly into the true bottom-left corner over the live fullscreen broadcast!
        asaCornerWatermark.animate().translationY(0f).alpha(0.35f).setDuration(240).start()
    }

    private fun revealHudAndScheduleAutoHide(delayMs: Long = 3800L) {
        showHudSmoothly()
        if (hasActivePlayback) {
            scheduleAutoHide(delayMs)
        }
    }

    private fun scheduleAutoHide(delayMs: Long) {
        uiHandler.removeCallbacks(autoHideRunnable)
        uiHandler.postDelayed(autoHideRunnable, delayMs)
    }

    // ==================== PASSWORD-LOCKED ADMIN SETTINGS ====================
    private fun promptAdminPinDialog() {
        uiHandler.removeCallbacks(autoHideRunnable)
        showHudSmoothly()

        val view = layoutInflater.inflate(R.layout.dialog_admin_pin, null)
        val pinBox = view.findViewById<EditText>(R.id.pinInputBox)

        AlertDialog.Builder(this)
            .setView(view)
            .setPositiveButton("Unlock") { _, _ ->
                val entered = pinBox.text?.toString() ?: ""
                if (storage.verifyAdminPassword(entered, remoteAdminPinHash)) {
                    showUnlockedAdminSettingsDialog()
                } else {
                    Toast.makeText(this, "❌ Incorrect Admin Password / PIN!", Toast.LENGTH_LONG).show()
                }
            }
            .setNegativeButton("Cancel", null)
            .show()
    }

    private fun showUnlockedAdminSettingsDialog() {
        val view = layoutInflater.inflate(R.layout.dialog_admin_settings, null)
        val urlInput = view.findViewById<EditText>(R.id.adminFirebaseUrlInput)
        val chkForceVlc = view.findViewById<CheckBox>(R.id.chkForceVlcAlways)
        val chkReconnect = view.findViewById<CheckBox>(R.id.chkAutoReconnect)
        val newPinInput = view.findViewById<EditText>(R.id.adminNewPinInput)

        urlInput.setText(storage.firebaseConfigUrl.ifBlank { FirebasePlaylistService.DEFAULT_FIREBASE_URL })
        chkForceVlc.isChecked = storage.forceVlcAlways
        chkReconnect.isChecked = storage.autoReconnect

        val dialog = AlertDialog.Builder(this)
            .setView(view)
            .setPositiveButton("Save Settings") { _, _ ->
                storage.firebaseConfigUrl = urlInput.text?.toString()?.trim() ?: ""
                storage.forceVlcAlways = chkForceVlc.isChecked
                storage.autoReconnect = chkReconnect.isChecked
                mainController.forceVlcAlways = chkForceVlc.isChecked
                mainController.autoReconnect = chkReconnect.isChecked
                miniController.autoReconnect = chkReconnect.isChecked

                val newPin = newPinInput.text?.toString()?.trim() ?: ""
                if (newPin.isNotEmpty()) {
                    storage.updateAdminPassword(newPin)
                    Toast.makeText(this, "Admin Password updated!", Toast.LENGTH_SHORT).show()
                }

                syncPlaylistFromFirebase(isInitialBoot = false)
            }
            .setNegativeButton("Close", null)
            .create()

        view.findViewById<Button>(R.id.btnAdminTestSync).setOnClickListener {
            storage.firebaseConfigUrl = urlInput.text?.toString()?.trim() ?: ""
            syncPlaylistFromFirebase(isInitialBoot = false)
            Toast.makeText(this, "Syncing from Firebase...", Toast.LENGTH_SHORT).show()
        }

        view.findViewById<Button>(R.id.btnAdminClearCache).setOnClickListener {
            storage.clearCachedChannels()
            allChannels.clear()
            refreshGroupSpinnerAndFilter()
            Toast.makeText(this, "Local channel cache cleared.", Toast.LENGTH_SHORT).show()
        }

        dialog.show()
    }

    // ==================== SCHEDULER & EPG ====================
    private fun showSchedulerDialog() {
        uiHandler.removeCallbacks(autoHideRunnable)
        showHudSmoothly()

        val view = layoutInflater.inflate(R.layout.dialog_scheduler, null)
        val chSpinner = view.findViewById<Spinner>(R.id.schedChannelSpinner)
        val startInput = view.findViewById<EditText>(R.id.schedStartInput)
        val endInput = view.findViewById<EditText>(R.id.schedEndInput)
        val chkMini = view.findViewById<CheckBox>(R.id.chkSchedMiniTarget)
        val summaryText = view.findViewById<TextView>(R.id.schedSummaryListText)

        val names = allChannels.map { it.name }
        chSpinner.adapter = ArrayAdapter(this, android.R.layout.simple_spinner_dropdown_item, names)

        fun renderSummary() {
            summaryText.text = if (schedules.isEmpty()) {
                "No scheduled broadcasts yet."
            } else {
                schedules.joinToString("\n") { s ->
                    "• ${s.timeDisplay} -> ${s.channelName} (${if (s.targetMini) "Mini TV" else "Main TV"})"
                }
            }
        }
        renderSummary()

        view.findViewById<Button>(R.id.btnAddSchedule).setOnClickListener {
            val idx = chSpinner.selectedItemPosition
            val ch = allChannels.getOrNull(idx) ?: return@setOnClickListener
            val stParts = startInput.text.toString().trim().split(":")
            val etParts = endInput.text.toString().trim().split(":")
            val sh = stParts.getOrNull(0)?.toIntOrNull() ?: return@setOnClickListener
            val sm = stParts.getOrNull(1)?.toIntOrNull() ?: 0
            val eh = etParts.getOrNull(0)?.toIntOrNull() ?: return@setOnClickListener
            val em = etParts.getOrNull(1)?.toIntOrNull() ?: 0

            schedules.add(
                ScheduleItem(
                    id = UUID.randomUUID().toString(),
                    title = ch.name,
                    channelId = ch.id,
                    channelName = ch.name,
                    streamUrl = ch.streamUrl,
                    startHour = sh.coerceIn(0, 23),
                    startMinute = sm.coerceIn(0, 59),
                    endHour = eh.coerceIn(0, 23),
                    endMinute = em.coerceIn(0, 59),
                    targetMini = chkMini.isChecked
                )
            )
            storage.saveSchedules(schedules)
            renderSummary()
        }

        view.findViewById<Button>(R.id.btnClearSchedules).setOnClickListener {
            schedules.clear()
            storage.saveSchedules(schedules)
            renderSummary()
        }

        AlertDialog.Builder(this)
            .setView(view)
            .setPositiveButton("Done", null)
            .show()
    }

    private fun evaluateSchedules() {
        if (schedules.isEmpty()) return
        val cal = Calendar.getInstance()
        val nowMins = cal.get(Calendar.HOUR_OF_DAY) * 60 + cal.get(Calendar.MINUTE)

        val winner = schedules.filter { s ->
            if (!s.enabled) return@filter false
            val st = s.startHour * 60 + s.startMinute
            val et = s.endHour * 60 + s.endMinute
            if (et > st) nowMins in st until et else (nowMins >= st || nowMins < et)
        }.maxByOrNull { it.priority }

        if (winner == null) {
            activeScheduledId = null
            return
        }
        if (activeScheduledId == winner.id) return

        val ch = allChannels.firstOrNull { it.id == winner.channelId }
            ?: ChannelItem(winner.channelId, winner.channelName, winner.streamUrl)
        activeScheduledId = winner.id
        if (winner.targetMini) playOnMini(ch, startMuted = true) else playOnMain(ch)
        Toast.makeText(this, "⏰ Scheduled Auto-Play: ${ch.name}", Toast.LENGTH_LONG).show()
    }

    private fun showEpgSummaryDialog() {
        val current = mainController.activeChannel
        val msg = if (current != null) {
            "Channel: ${current.name}\nCategory: ${current.category}\nGroup: ${current.group}\n\nLive broadcast active via Firebase Central Playlist."
        } else {
            "Select a channel from the right-side Channel Library to view live program info."
        }
        AlertDialog.Builder(this)
            .setTitle("📖 Live Program Guide (EPG)")
            .setMessage(msg)
            .setPositiveButton("OK", null)
            .show()
    }

    private fun enterAndroidSystemPip() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            hideHudSmoothly()
            val params = PictureInPictureParams.Builder()
                .setAspectRatio(Rational(16, 9))
                .build()
            enterPictureInPictureMode(params)
        }
    }

    // ==================== ANDROID TV REMOTE CONTROL (D-PAD & CHANNEL UP/DOWN) ====================
    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        if (event.action == KeyEvent.ACTION_DOWN) {
            when (event.keyCode) {
                KeyEvent.KEYCODE_DPAD_CENTER, KeyEvent.KEYCODE_ENTER -> {
                    if (!hudVisible) {
                        revealHudAndScheduleAutoHide(5000L)
                        channelsRecyclerView.requestFocus()
                        return true
                    }
                }
                KeyEvent.KEYCODE_MENU -> {
                    revealHudAndScheduleAutoHide(6000L)
                    channelsRecyclerView.requestFocus()
                    return true
                }
                KeyEvent.KEYCODE_CHANNEL_UP, KeyEvent.KEYCODE_PAGE_UP -> {
                    stepChannel(-1)
                    return true
                }
                KeyEvent.KEYCODE_CHANNEL_DOWN, KeyEvent.KEYCODE_PAGE_DOWN -> {
                    stepChannel(+1)
                    return true
                }
                KeyEvent.KEYCODE_BACK -> {
                    if (hudVisible && hasActivePlayback) {
                        hideHudSmoothly()
                        return true
                    }
                }
                else -> {
                    if (!hudVisible) {
                        revealHudAndScheduleAutoHide(5000L)
                    } else if (hasActivePlayback) {
                        scheduleAutoHide(5000L)
                    }
                }
            }
        }
        return super.dispatchKeyEvent(event)
    }

    override fun onDestroy() {
        uiHandler.removeCallbacksAndMessages(null)
        mainController.releaseAll()
        miniController.releaseAll()
        super.onDestroy()
    }
}
