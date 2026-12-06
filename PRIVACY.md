# 隐私说明 / Privacy

**中文**

「DesktopDance Lite」不收集、不保存、不上传你的任何数据。

- **不联网。** 程序里没有任何联网的代码，不包含广告或统计。音频解码与播放用本地库 NAudio，同样不联网。
- **桌面文件：** 只向系统要桌面上文件的名字、图标和位置（和资源管理器里显示的一样，图片、PDF 等会是一张内容缩略图），用来画会动的副本。程序自己不读取、不保存文件内容，不会移动、改名或删除任何文件。
- **音乐：** 只有一首随 EXE 一起发布的内置 MP3，在内存里解码播放，并实时分析节拍让图标跟着跳。不录音、不保存、不发送到任何地方。
- **保存在你电脑上的东西：** 一份运行日志和（可选）动作数据覆盖文件，位于 `%LocalAppData%\DesktopDanceLite\`。日志里会有桌面图标的名字和壁纸文件的路径（通常带电脑用户名）。它们只在你的电脑上，删掉这个文件夹即可清除。个别机器（没有 ACM MP3 解码器的 Windows N 版）上会用 Media Foundation 解码，此时会在此文件夹留一份 `song-cache.mp3` 缓存。
- **权限：** 不需要管理员权限。Esc 是全局热键，只在跳舞期间占用，程序退出即释放。程序不申请麦克风、摄像头或屏幕录制。

有问题可以在本仓库提 issue。

---

**English**

DesktopDance Lite does not collect, store, or upload any of your data.

- **No network.** The app contains no networking code, no ads, no analytics. Audio decoding/playback uses the local NAudio library, which also does not use the network.
- **Desktop files:** the app only asks Windows for the names, icons, and positions of desktop items (thumbnails for pictures and PDFs, as shown in Explorer) to draw moving copies. It never reads file contents and never moves, renames, or deletes anything.
- **Music:** a single built-in MP3 shipped inside the EXE is decoded in memory, played back, and analyzed in real time for the beat. Nothing is recorded, saved, or sent anywhere.
- **Stored on your computer:** a run log and an optional motion-data override live in `%LocalAppData%\DesktopDanceLite\`. The log contains desktop icon names and the wallpaper file path. Deleting that folder removes everything. On Windows N editions (no ACM MP3 codec), Media Foundation is used for decoding and leaves a `song-cache.mp3` there.
- **Permissions:** no administrator rights are needed. Esc is a global hotkey held only while dancing and released on exit. No microphone, camera, or screen-recording access is requested.
