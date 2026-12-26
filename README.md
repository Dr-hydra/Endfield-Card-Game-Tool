# 环带斗牌助手

《明日方舟：终末地》环带斗牌的 Windows 悬浮助手。通过游戏窗口画面识别手牌和公开出牌，在牌桌上显示建议、余牌和最近行动。默认仅提示，支持本地离线推理。

[最新版本](https://github.com/Dr-hydra/Endfield-Card-Game-Tool/releases/latest) · [快速开始](#快速开始) · [常见问题](#常见问题) · [反馈问题](https://github.com/Dr-hydra/Endfield-Card-Game-Tool/issues) · [构建与验证](#构建与验证)

## 下载 v0.2.6

| Windows x64 | 大小 | 如何启动 |
| --- | ---: | --- |
| **[安装版 EXE](https://github.com/Dr-hydra/Endfield-Card-Game-Tool/releases/download/v0.2.6/Endfield-Card-Game-Tool-0.2.6-win-x64.exe)** | 约 41 MiB | 运行安装程序，从开始菜单打开「环带斗牌助手」或「Endfield Cards」。 |
| **[绿色版 ZIP](https://github.com/Dr-hydra/Endfield-Card-Game-Tool/releases/download/v0.2.6/Endfield-Card-Game-Tool-0.2.6-portable.zip)** | 约 55 MiB | 完整解压到独立目录，运行 `Endfield.CardGame.exe`。请保留 `Models`、`Music`、`Soundboard` 文件夹和所有 DLL。 |

两种版本功能相同，均含 HyperDou-Net 1.0 和 CPU 推理库。GitHub 发布页中的 `Source code` 仅供开发者构建。

- **运行环境**　Windows 10 版本 2004 或更高版本、Windows 11，x64。缺少依赖时请安装 [.NET 10 桌面运行时 x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0) 和 [Microsoft Visual C++ x64 运行库](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)。
- **启动权限**　助手启动时会请求管理员权限，以便向同样以管理员身份运行的游戏发送鼠标输入。当前发布包未做代码签名，请从本仓库下载。
- **更新**　先退出旧版。安装版可覆盖安装，绿色版建议解压到新目录。两种版本共用当前 Windows 用户的设置。

## 快速开始

支持中英文游戏画面识别。可点主窗口右上角的 **English / 中文** 即时切换语言，选择会自动保存。首次使用时，中文系统显示中文，其他系统显示英文。切换助手语言不会更换语音包或游戏语言。

**English** · Select **English** in the top right to switch the interface and overlay. Your choice is saved. Use **Connect** for a live game or **Open replay** for a local video. Start with **Hints** to check recognition. **Auto play** controls the mouse for one game. **Start series** also handles matchmaking. Use **Pause** to take over.

The bundled voices are in Chinese. Recognition has been checked against Chinese and English replays. The assistant recognizes both **Stand** and **Forfeit** as passes during play. In **History**, use `You`, `Left`, `Right`, `SJ` (small joker), `BJ` (big joker) and `Pass`.

1. 打开游戏并进入活动主页，建议使用 **16∶9 无边框窗口**。首次使用可先在训练模式核对识别结果。
2. 启动助手，在「对局」页选择 `Endfield`，点击「连接游戏」。切回游戏即可看到悬浮层。
3. 按需选择操作方式。自动模式会移动系统鼠标，想自己操作时，先点悬浮条的「暂停」。

| 你想做什么 | 操作 |
| --- | --- |
| 只看建议 | 保持「仅提示」。黄色标记指向推荐牌，左右面板显示出牌记录和余牌统计。 |
| 自动打完当前局 | 点击「开启本局自动」。助手会处理叫抢、逐张选牌、核对、出牌和过牌，结算后停止。 |
| 连续打几局 | 在「局数」填入正整数，点「开始连打」，然后切回游戏。助手会选择三人环带斗牌、匹配并在结算后续局，达到局数后停止。 |
| 复盘本地录像 | 点「打开录像」。可以暂停、倍速、拖动进度和查看叠加层。回放不会发送鼠标输入。 |

连打开始时，正在进行的一局计入总数，已停留在结算页的上一局不计。中途离场会暂停，该局不计作完成。切出游戏也会暂停自动操作，切回后可在悬浮条上恢复。

![环带斗牌助手对局页，包含游戏窗口选择、录像入口、局数、决策和牌桌概览](docs/main-window.png)

## 战术表情

在「设置 → 战术表情」勾选需要的选项，点「保存并应用」。三项默认关闭，只在本局自动或连打时生效。表情通过游戏内面板发送，牌桌上的其他人也能看到。

- **自动打招呼**　开局等待其他人出牌时发一次「你好」。
- **自动催促**　同一人思考达到设定时间后发「请快一点」，默认等 8 秒，每回合最多一次。
- **自动交流**　根据牌型、阵营和余牌张数选择表情，默认触发概率为 50%。

三项共用最短发送间隔，默认 12 秒。如果出牌轮次变化或面板未能及时确认，助手会跳过本次表情，优先处理出牌。轮到自己、手动打开表情面板、游戏失焦或暂停时不会自动发送。仅提示和录像回放也不会操作鼠标。

## 对局声音

打开「声音」，切换「启用对局声音」会立即保存并应用当前声音设置。单独调整音色或音量后，点击「保存并应用」。底栏显示开关状态。首次启动或从无声音设置的旧版升级时默认开启，手动关闭后会保持关闭。试听无需开启。游戏切到后台、录像暂停或拖动进度时暂停播放。快进重建的历史行动会跳过报牌。

- **语音包**　两个版本均内置 128 个报牌和提示、32 个闲聊片段及 7 个牌桌和结算音效，首次启动即可离线使用。文件缺失时会读取本机缓存，也可点击「补全语音包」从 [斗地主音效板](https://jarryherr.github.io/doudizhu-soundboard/) 仅下载缺失片段，存放在 `%LOCALAPPDATA%\Dr-hydra\EndfieldCardGame\Soundboard`。
- **分座位报牌**　本人、左家和右家分别可选自动、男声、女声或静音。自动按通用、男声、女声顺序选取。指定音色缺失时尝试通用语音。座位静音只关闭该座位语音。叫抢、牌型与过牌、余牌提醒、牌桌特效、录像声音均可单独开关。
- **随机闲聊**　默认关闭。开启后，普通出牌且没有余牌提醒或结算时，按设置的概率在报牌后接一句闲聊，默认 20%，两次触发间隔至少 12 秒。各回合的语音可以同时播放，新报牌不会打断上一句。每一手仍先报牌，再接余牌提醒或闲聊。
- **背景与结算音乐**　识别到游戏内活动页或匹配界面时循环播放大厅曲，发牌后切到普通对局曲。本局首次打出炸弹或王炸后切到紧张曲，任意一方剩 1–2 张牌时优先播放余牌警告曲。确认胜负后播放一次对应结算曲。可在下拉框中分别选曲、清除和试听。优先使用自选文件，其次是自定义音效包，最后是程序目录下的 `Music` 内置曲目。语音、特效和音乐音量独立调节。

### 自定义音效包

选择本地目录，按下表命名。支持 MP3、WAV、M4A 和 WMA，实际播放取决于系统解码器。只需放入要替换的片段，自定义通用语音也会覆盖内置包的对应男女声。文件保留在原目录，修改后重新保存声音设置即可刷新。

| 用途 | 相对路径示例 |
| --- | --- |
| 单张、对子、三张 | `男声/3.mp3`、`女声/小王.wav`、`男声/对10.mp3`、`女声/三个K.mp3` |
| 组合牌 | `通用/三带一.mp3`、`通用/三带一对.mp3`、`男声/顺子.mp3`、`女声/连对.mp3`、`女声/飞机.mp3`、`男声/四带二.mp3`、`男声/四带两对.mp3`、`通用/炸弹.mp3`、`通用/王炸.mp3` |
| 叫抢、过牌和提醒 | `男声/叫地主.mp3`、`女声/不叫.mp3`、`男声/抢地主.mp3`、`女声/不抢.mp3`、`通用/过牌.mp3`、`男声/剩一张.mp3`、`女声/剩两张.mp3` |
| 随机变体 | `女声/闲聊#1.mp3`、`女声/闲聊#2.mp3`，其他片段也支持 `#` 后缀 |
| 特效 | `特效/发牌.wav`、`特效/出牌.wav`、`特效/炸弹.wav`、`特效/胜利.wav` |
| 背景与结算音乐 | `主菜单界面.mp3`、`常规对局背景音乐.mp3`、`紧张对局.mp3`、`一张牌_两张牌警告音乐.mp3`、`胜利音乐.mp3`、`失败音乐.mp3` |

也可在目录根部放置可选的 `pack.json`，用相对路径覆盖同名映射。语音和特效随机选播，音乐取每项第一首可用曲目。语音补全只处理语音和音效。

```json
{
  "男声.对3": ["clips/pair3.wav"],
  "女声.闲聊": ["clips/a.mp3", "clips/b.mp3"],
  "音乐.Tense": ["music/theme.mp3"],
  "音乐.Win": ["music/win.mp3"],
  "音乐.Lose": ["music/lose.mp3"]
}
```

## 录制悬浮层

在「设置」勾选「允许录制悬浮层」，使用窗口采集并在录屏软件中选择显示器采集。切换到可见区域截屏时，助手会自动从录制画面中隐藏，避免悬浮层干扰识别。

## 决策与隐私

- **本地 AI**　默认使用 HyperDou-Net 1.0，在 CPU 上离线运行，无需配置密钥。模型叫分为正时争夺，零分时放弃。首次叫抢沿用原逻辑。确认本人已参与争夺、同一手牌再次轮到自己时，如果两家都已争夺，助手将这两次争夺合并为一次 1 分叫牌交给模型评估。模型可选放弃、2 分或 3 分。
- **云端 AI**　在「设置」填写接口地址、协议、模型名和密钥。支持 Chat Completions 和 Responses，服务须支持严格 JSON Schema。可用虚构牌局测试兼容性。云端失败时会暂停，不会自动切换模型。
- **数据范围**　云端仅接收决策需要的手牌、公开局面和候选动作，不上传画面、昵称或 UID。密钥按服务地址保存在 Windows 凭据管理器。使用前请核对服务商的数据政策与费用。
- **出牌节奏**　每个本人回合在首次选牌或过牌前随机等待 500–1500 毫秒。可在设置中修改范围，两项都填 0 即可关闭。倒计时紧张时会缩短或跳过等待。

## 常见问题

| 现象 | 处理方法 |
| --- | --- |
| 找不到游戏窗口或看不到悬浮层 | 刷新窗口列表后重新连接，确认游戏在前台。独占全屏下可尝试无边框窗口。窗口采集不可用时，可在设置里改用可见区域截屏。 |
| 提示「桌面牌未读全」 | 等待出牌动画结束。若持续出现，先手动接管，再到「画面校准」框选整幅牌桌、排除黑边，按需微调出牌区。 |
| 炸弹、王炸或顺子动画遮住出牌 | 助手会等待动画结束。本人手牌和各家余数已稳定且能确认出牌时，记录来源显示「手牌差」。对手牌面未读全时继续等待，助手不会因动画重复提交。 |
| 余牌显示问号 | 中途接入或漏读后，先前的点数分布无法确认。助手会在局面可核实时继续。也可到「牌局记录」补齐开局手牌和行动。 |
| 自动操作暂停 | 检查焦点、遮挡、倒计时和实际抬起的牌。核对后点「恢复」。选择三人模式和叫抢最多补点两次，开始匹配、再来一局和正式出牌不会重复提交。 |

### 反馈问题

请在 [Issues](https://github.com/Dr-hydra/Endfield-Card-Game-Tool/issues) 附上助手版本、窗口分辨率、系统缩放、出错时间和复现步骤。可从 `%LOCALAPPDATA%\Dr-hydra\EndfieldCardGame` 下的 `session-日期.jsonl` 截取对应时间段。日志包含手牌和行动，请先检查内容并隐去个人信息，不要提交密钥。日志记录可在设置中关闭。

<details>
<summary>如何读日志</summary>

- `bidDecision` 记录首次叫抢（`initial`）或再次争夺（`rebid`）、本人手牌、两家选择和最终动作。本地模式另记四档原始分数和可选分值，分数不代表胜率。
- `position` 表示已确认的牌局变化。双排顺子、连对和飞机会合并识别，再按减牌张数核对。`rows` 记录读到的两排点数。
- `observation` 表示临时识别问题，`candidateRows` 是未确认的点数候选。`pause` 表示助手已暂停。
- `input` 表示输入尝试。`Attempt` 为尝试次数，`Parked` 表示是否已发出移开光标的操作。是否成功出牌要看后续的画面确认。

</details>

## 构建与验证

[规格书](Skydive/斗地主悬浮助手规格书-v2.md) · [回放标注](Skydive/斗地主回放标注.json) · [第三方组件与模型来源](THIRD-PARTY.md)

v0.2.6 通过 126 项自动化测试。三局中英文录像标注数据共 87 次行动，覆盖座位、牌面、余数和播报事件。录像和模拟输入无法覆盖所有实机环境，画面遮挡、非标准宽高比和游戏更新仍可能造成误识别。

<details>
<summary>从源码构建 Windows x64 版本</summary>

使用 .NET 10 SDK 和 PowerShell 7。构建安装器还需要 Inno Setup 6。仅从原始权重转换模型时需要 Python，以下以 Python 3.12 为例。若已有转换好的模型，放在 `artifacts/Models/hyperdou.onnx`，可跳过 Python 和模型准备步骤。

```powershell
python -m venv artifacts/build-env
$python = "artifacts/build-env/Scripts/python.exe"
& $python -m pip install torch==2.7.0 --index-url https://download.pytorch.org/whl/cpu
& $python -m pip install numpy==2.2.5 onnx==1.18.0 onnxruntime==1.26.0
./tools/PrepareModels.ps1 -Python $python
dotnet test Endfield.CardGame.slnx -c Release
./tools/Publish.ps1 -Versioned
```

安装器生成在 `artifacts/installer/`，绿色版目录为 `artifacts/portable-0.2.6/`。只需要绿色版目录时可加 `-DirectoryOnly`。使用 `PrepareModels.ps1 -IncludeBaseline` 可额外下载 DouZero-WP 作开发对照，其权重不进入发布包。

</details>

<details>
<summary>用本地录像复核识别与决策</summary>

原始录像不随仓库分发。以下命令先根据画面独立识别并跟踪，再与标注核对。`--simulate` 在内存中模拟导航、叫抢和本人出牌，不发送系统输入。

```powershell
$labels = "Skydive/斗地主回放标注.json"
dotnet run -c Release --project tools/ReplayCheck -- verify 202612231549.mp4 12 0 $labels A --simulate artifacts/Models
dotnet run -c Release --project tools/ReplayCheck -- verify QQ20261224-031943.mp4 12 0 $labels EN1 --simulate artifacts/Models
dotnet run -c Release --project tools/ReplayCheck -- verify QQ20261223-154028-HD.mp4 12 0 $labels B1 _ _ A --simulate artifacts/Models
```

</details>

## 交流与许可

作者 [Dr-hydra](https://github.com/Dr-hydra) · [B 站](https://space.bilibili.com/441133155) · [小黑盒](https://www.xiaoheihe.cn/app/user/profile/38080236) · QQ 群 `851586605` · [Discord](https://discord.gg/F49akXaxy8)

赞助完全自愿，可通过应用「关于」页、[爱发电](https://afdian.com/u/e9a7e6ac6fa411ed980752540025c377)、[PayPal](https://paypal.me/hydra405) 或 [Ko-fi](https://ko-fi.com/hydra405) 支持开发。

本项目为独立的非官方工具，与游戏开发商及发行商无关。请遵守游戏规则和服务条款，自行评估自动操作、误识别和账号限制等风险。作者不保证识别准确率、胜率或账号安全。

Copyright © 2026 Dr-hydra。自有代码采用 [AGPL-3.0-only](LICENSE)，第三方组件与权重保留各自许可。
