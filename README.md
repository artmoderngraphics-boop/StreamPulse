# StreamPulse TV & Radio Studio (Windows 10/11 — C# + WPF + LibVLC)

**StreamPulse** යනු Windows 10 සහ 11 සඳහා නිර්මාණය කරන ලද නවීන **Live TV සහ Internet Radio** player එකකි. මෙහි **Dual Picture-in-Picture (Main Fullscreen TV + Draggable/Resizable Floating Mini TV)**, **Default Player සිට LibVLC වෙත ස්වයංක්‍රීයව මාරු වීම (Auto VLC Fallback)**, **Priority සහිත Smart Scheduler**, **XMLTV EPG Guide**, සහ **YouTube Live / M3U / M3U8** පහසුකම් ඇතුළත් වේ.

---

## ප්‍රධාන පහසුකම් (Key Features)

### 1. Live TV & Dual Floating Mini TV (PiP)
- **Main TV Player:** HD / Fullscreen playback (`F`, `F11`, හෝ Video එක මත Double-Click), Channel logo, Channel name, සහ **Last Played Channel** මතක තබාගැනීම.
- **Floating Mini TV (PiP):** Main TV එක Fullscreen දමා බලන අතරතුරදීම **ඉහළ දකුණු කෙළවරේ (Top-Right)** දෙවන චැනල් එකක් කුඩාවට play කිරීමේ හැකියාව (`⧉` බොත්තම හෝ `P` key).
- **Drag & Resize:** Mini TV එක Mouse එකෙන් කැමති තැනකට ඇදගෙන යාමටත් (Drag), කොන් වලින් ඇද ප්‍රමාණය (Size) වෙනස් කිරීමටත් හැක.
- **Always on Top over Fullscreen:** Main TV එක Fullscreen කළත් Mini TV එක ඊට උඩින් නොකඩවා පෙනෙන්නට තබයි (`📌` Pin toggle).
- **Independent Controls & Channel Swap:** Main සහ Mini players දෙකටම වෙන වෙනම Volume / Mute සහ Channel selectors ඇති අතර `⇄ Swap PiP` (`S` key) මගින් ක්ෂණිකව දෙක අතර චැනල් මාරු කළ හැක.

### 2. Default Player + Auto VLC Fallback Engine
- පළමුව Default WPF Player එකෙන් play කිරීමට උත්සාහ කර, එම ලින්ක් එක play නොවේ නම් (හෝ HLS/RTMP/TS codec අවශ්‍ය නම්) **ස්වයංක්‍රීයවම Embedded LibVLC Engine එකට මාරු වේ**.
- `⚡ Force VLC` බොත්තමෙන් ඕනෑම වේලාවක කෙලින්ම LibVLC වෙත මාරු කළ හැකි අතර `🟠 Ext VLC` මගින් පරිගණකයේ ස්ථාපනය කර ඇති බාහිර VLC Media Player (`vlc.exe`) තුළ විවෘත කිරීමටද පුළුවන.
- **Auto Reconnect:** Stream එකක් disconnect වුවහොත් ස්වයංක්‍රීයව නැවත සම්බන්ධ වේ.

### 3. Internet Radio Mode
- Radio චැනල් සඳහා වෙනම **📻 Radio** category tab එකක්.
- **Animated Equalizer**, Station Logo, සහ Stream එකෙන් ලැබෙන **Now Playing Song Metadata (ICY Title)** පෙන්වීම.
- **Background Playback (System Tray):** App එක minimize කළ විට System Tray එකෙහි ක්‍රියාත්මක වෙමින් පසුබිමේ රේඩියෝව සහ Scheduler එක නොකඩවා ධාවනය වේ.

### 4. Playlist Manager & Clear Playlist Option
- **M3U / M3U8 File Import** සහ **Web Playlist URL / YouTube Live Link** paste කර load කිරීම.
- Playlists කිහිපයක් save කර තබාගැනීම සහ **Auto-Refresh** පහසුකම.
- **Clear Playlist Option:** Top Bar එකේ ඇති `🗑 Clear List` බොත්තමෙන් හෝ Playlist Manager තුළින් එකවර සියලුම Playlists සහ Channels ඉවත් (Clear) කළ හැක.
- **Favorites (★), Instant Search, සහ Groups** (News, Sports, Movies, Country ආදිය).

### 5. Smart Schedule Manager & EPG Guide
- **One-Time (එක් දිනකට), Daily (දිනපතා), සහ Weekly (සතියේ තෝරාගත් දිනවල)** Start Time සහ End Time ලබා දී Main TV හෝ Mini TV එකෙහි ස්වයංක්‍රීයව චැනල් play වීමට සැකසිය හැක.
- **Priority Conflict Resolution (P1–P10):** එකම වේලාවට Schedules දෙකක් වැටුණු විට වැඩි Priority අගයක් ඇති වැඩසටහනට ප්‍රමුඛතාවය ලබා දෙයි.
- **EPG Guide:** XMLTV (`.xml` / `.xml.gz`) URL හෝ ගොනු මගින් රූපවාහිනී වැඩසටහන් කාලසටහන බලා එතැනින්ම Schedule කිරීමට හැක.
- **Dark / Light Theme** සහ **Compact Mini Mode**.

---

## GitHub මගින් `.exe` සහ `Setup Installer` හදාගන්නා ආකාරය (පියවරෙන් පියවර)

මෙම project එක තුළ **GitHub Actions Workflow** (`.github/workflows/build-windows.yml`) සියල්ල සූදානම් කර ඇත. ඔබට Visual Studio හෝ කිසිදු මෘදුකාංගයක් ඔබේ පරිගණකයේ install කිරීමට අවශ්‍ය නැත!

1. **GitHub ගිණුමට ලොග් වී** අලුත් Repository එකක් සාදන්න (උදා: `StreamPulse-TV-Radio`).
2. මෙම folder එකේ ඇති සියලුම files සහ folders (`.github` folder එකද ඇතුළුව!) එම repository එකේ `main` branch එකට upload / push කරන්න:
   ```bash
   git init
   git add .
   git commit -m "Initial commit: StreamPulse TV & Radio Studio"
   git branch -M main
   git remote add origin https://github.com/<ඔබේ-username-එක>/StreamPulse-TV-Radio.git
   git push -u origin main
   ```
   *(GitHub Web අතුරුමුහුණතෙන් drag-and-drop කර upload කරන්නේ නම් `.github/workflows/build-windows.yml` ගොනුවත් අනිවාර්යයෙන්ම ඇතුළත් වන බවට වගබලා ගන්න).*
3. Repository එකේ ඉහළ ඇති **Actions** tab එක වෙත යන්න.
4. **"Build Windows EXE & Setup Installer"** workflow එක ස්වයංක්‍රීයව run වී මිනිත්තු 2–3 කින් කොළ පැහැති හරි ලකුණ (✅) වැටෙනු ඇත.
5. එම build එක මත click කළ විට පහළ **Artifacts** කොටසේ ඔබට download කරගැනීමට ගොනු දෙකක් ලැබේ:
   - **`StreamPulse-Portable-win-x64`** — Extract කර කෙලින්ම `StreamPulse.exe` double-click කර භාවිතා කළ හැකි Portable version එක.
   - **`StreamPulse-Setup-Installer-win-x64`** — Desktop shortcut සමඟ සාමාන්‍ය Windows මෘදුකාංගයක් ලෙස install කළ හැකි `StreamPulse-Setup-win-x64.exe` ගොනුව.

---

## Keyboard Shortcuts

| යතුර (Key) | ක්‍රියාව (Action) |
|---|---|
| `F` / `F11` / Double-Click | Fullscreen On / Off (Mini TV එක ඉහළින්ම පෙනේ) |
| `Esc` | Fullscreen වලින් ඉවත් වීම |
| `P` | Floating Mini TV (PiP) විවෘත කිරීම / වැසීම |
| `S` | Main TV සහ Mini TV අතර චැනල් හුවමාරු කිරීම (Swap) |
| `V` | වත්මන් චැනල් එක LibVLC Engine එකට මාරු කිරීම |
| `M` | Main Player Mute / Unmute |
| `Up` / `Down` | Main Volume වැඩි / අඩු කිරීම |
| `PageUp` / `PageDown` | පෙර / මීළඟ චැනල් එකට මාරු වීම |
