# 环带斗牌助手

《明日方舟：终末地》环带斗牌的 Windows 悬浮助手。通过游戏窗口画面识别手牌和公开出牌，在牌桌上显示建议、余牌和最近行动。默认仅提示，支持本地离线推理。

[最新版本](https://github.com/Dr-hydra/Endfield-Card-Game-Tool/releases/latest) · [快速开始](#快速开始) · [常见问题](#常见问题) · [反馈问题](https://github.com/Dr-hydra/Endfield-Card-Game-Tool/issues) · [构建与验证](#构建与验证)

## 下载 v0.2.3

| Windows x64 | 大小 | 如何启动 |
| --- | ---: | --- |
| **[安装版 EXE](https://github.com/Dr-hydra/Endfield-Card-Game-Tool/releases/download/v0.2.3/Endfield-Card-Game-Tool-0.2.3-win-x64.exe)** | 39.19 MiB | 运行安装程序，从开始菜单打开「环带斗牌助手」。 |
| **[绿色版 ZIP](https://github.com/Dr-hydra/Endfield-Card-Game-Tool/releases/download/v0.2.3/Endfield-Card-Game-Tool-0.2.3-portable.zip)** | 52.46 MiB | 完整解压到独立目录，运行 `Endfield.CardGame.exe`。请保留 `Models` 文件夹和所有 DLL。 |

两种版本功能相同，均含 HyperDou-Net 1.0 和 CPU 推理库。GitHub 发布页中的 `Source code` 仅供开发者构建。

- **运行环境**　Windows 10 版本 2004 或更高版本、Windows 11，x64。缺少依赖时请安装 [.NET 10 桌面运行时 x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0) 和 [Microsoft Visual C++ x64 运行库](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)。
- **启动权限**　助手启动时会请求管理员权限，以便向同样以管理员身份运行的游戏发送鼠标输入。当前发布包未做代码签名，请从本仓库下载。
- **更新**　先退出旧版。安装版可覆盖安装，绿色版建议解压到新目录。两种版本共用当前 Windows 用户的设置。

## 快速开始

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

v0.2.3 通过 107 项自动化测试。两个完整录像样本共 41 次行动，已核对座位、牌面和余数。另有两段中途离场录像和一段重复录制。录像和模拟输入无法覆盖所有实机环境，画面遮挡、非标准宽高比和游戏更新仍可能造成误识别。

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

安装器生成在 `artifacts/installer/`，绿色版目录为 `artifacts/portable-0.2.3/`。只需要绿色版目录时可加 `-DirectoryOnly`。使用 `PrepareModels.ps1 -IncludeBaseline` 可额外下载 DouZero-WP 作开发对照，其权重不进入发布包。

</details>

<details>
<summary>用本地录像复核识别与决策</summary>

原始录像不随仓库分发。以下命令先根据画面独立识别并跟踪，再与标注核对。`--simulate` 在内存中模拟导航、叫抢和本人出牌，不发送系统输入。

```powershell
$labels = "Skydive/斗地主回放标注.json"
dotnet run -c Release --project tools/ReplayCheck -- verify 202612231549.mp4 12 0 $labels A --simulate artifacts/Models
dotnet run -c Release --project tools/ReplayCheck -- verify QQ20261223-154028-HD.mp4 12 0 $labels B1 _ _ A --simulate artifacts/Models
```

</details>

## 交流与许可

作者 [Dr-hydra](https://github.com/Dr-hydra) · [B 站](https://space.bilibili.com/441133155) · [小黑盒](https://www.xiaoheihe.cn/app/user/profile/38080236) · QQ 群 `851586605` · [Discord](https://discord.gg/F49akXaxy8)

赞助完全自愿，可通过应用「关于」页、[爱发电](https://afdian.com/u/e9a7e6ac6fa411ed980752540025c377)、[PayPal](https://paypal.me/hydra405) 或 [Ko-fi](https://ko-fi.com/hydra405) 支持开发。

本项目为独立的非官方工具，与游戏开发商及发行商无关。请遵守游戏规则和服务条款，自行评估自动操作、误识别和账号限制等风险。作者不保证识别准确率、胜率或账号安全。

Copyright © 2026 Dr-hydra。自有代码采用 [AGPL-3.0-only](LICENSE)，第三方组件与权重保留各自许可。
