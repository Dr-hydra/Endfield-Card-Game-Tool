# 环带斗牌助手

Windows x64 上的独立 WPF 悬浮助手。使用窗口画面识别环带斗牌、记录公开行动、推荐出牌。0.2.2 支持自动叫抢、单局自动、指定局数连打和录像回放。默认仅提示。

## 使用

1. 安装 [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0) 和 [Visual C++ x64 运行库](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)。安装器及免安装目录均已包含模型和推理库。建议使用 16∶9 无边框窗口。启动 `Endfield.CardGame.exe` 时会请求管理员权限。
2. 进入活动主页，选择 Endfield。点击“连接游戏”后可只读观察，也可直接填入局数并点“开始连打”，然后切回游戏。每次输入都会移动系统鼠标。请在允许使用助手的场景中使用。
3. “开启本局自动”处理本人身份争夺、选牌、核对、出牌和过牌，不主动进入匹配。“开始连打”还会选择环带斗牌并进入匹配，结算后按剩余局数续局。进行中的对局计入，已在结算页的上一局不计。手动提前离场会暂停，不计作完成。
4. 悬浮条可拖动、折叠、暂停、恢复或切回仅提示。切出游戏会暂停自动输入。更正记录、重置或修改识别区域后，重新确认自动模式。窗口关闭后请刷新列表并重新连接。
5. “打开录像”使用 Windows 媒体解码器，只读播放，可拖动进度条重建历史。记录页可从开局重新校验每一手。校准页支持局部框选，单独保存。日志位于 `%LOCALAPPDATA%\Dr-hydra\EndfieldCardGame`，可在设置中关闭。

在设置页调整“出牌随机延迟”。默认每个本人回合在首次选牌或过牌前等待 500–1500 毫秒。两项都填 0 可关闭。倒计时紧张时缩短或跳过等待。等待期间仍然检查牌面、暂停和手动接管。

选择三人模式和叫抢后，助手会尝试把光标移出按钮。只有原按钮仍显示、画面稳定且窗口仍在前台时才会补点，最多两次。叫抢还要求本人手牌和对方选择不变、倒计时继续下降，沿用同一次 AI 结果。开始匹配、再来一局和正式出牌均不自动重发。日志的 `Attempt` 表示第几次尝试，`Parked` 表示是否已发出移开光标的操作。

“关于”页提供本项目地址、问题反馈、作者主页、交流群、赞助方式和免责声明。赞助自愿。

双排顺子、连对和飞机按上下两排合并识别，再用减牌张数核对。若没读全，状态栏显示具体座位和减牌张数。已经过余数核验的牌型，不会因后续帧少读一张而改判。日志中的 `rows` 为合并结果的两排点数，`candidateRows` 是出现矛盾时的识别候选，不保存原图。

本地 AI 使用 HyperDou-Net 1.0，CPU 离线推理。将模型的叫分动作映射到争夺或放弃。对局信息缺失时，会在可核实的本人回合重新同步，未知点数显示问号，推荐质量可能下降。无法核对时保持等待。手动选牌、焦点变化和输入无反馈等情况需要接管。

云端使用用户配置的 Chat Completions 或 Responses 服务，要求严格 JSON Schema。先用设置页的虚构牌局测试兼容性。只发送决策所需的本人手牌、公开信息和候选动作，不发送截图。建议使用受信任的 HTTPS 地址。密钥按地址保存在 Windows 凭据管理器。云端失败时不会自动切换成本地。

## 构建

需要 Windows x64、.NET 10 SDK、PowerShell 7。构建安装器使用 Inno Setup 6。只有从原始权重导出时需要 Python，以下使用 Python 3.12。权重和上游模型定义按固定版本下载至本地 `artifacts`。已有转换件可放在 `artifacts/Models/hyperdou.onnx`。

```powershell
python -m venv artifacts/build-env
$python = "artifacts/build-env/Scripts/python.exe"
& $python -m pip install torch==2.7.0 --index-url https://download.pytorch.org/whl/cpu
& $python -m pip install numpy==2.2.5 onnx==1.18.0 onnxruntime==1.26.0
./tools/PrepareModels.ps1 -Python $python
dotnet test Endfield.CardGame.slnx -c Release
./tools/Publish.ps1 -Versioned
```

只需免安装目录可加 `-DirectoryOnly`。安装器输出到 `artifacts/installer/`，目录版位于 `artifacts/portable-0.2.2/`。如需比较 DouZero-WP，使用 `PrepareModels.ps1 -IncludeBaseline`，三份对照权重不会进入发布包。

## 验证

[规格与验收场景](Skydive/斗地主悬浮助手规格书-v2.md) · [录像标注](Skydive/斗地主回放标注.json) · [第三方声明](THIRD-PARTY.md)

开发者可使用本地原始录像运行以下命令。识别及跟踪完成后才读取标注。`--simulate` 对真实观测运行叫抢、导航和本人回合的内存模拟，不发送系统输入。

```powershell
$labels = "Skydive/斗地主回放标注.json"
dotnet run -c Release --project tools/ReplayCheck -- verify 202612231549.mp4 12 0 $labels A --simulate artifacts/Models
dotnet run -c Release --project tools/ReplayCheck -- verify QQ20261223-154028-HD.mp4 12 0 $labels B1 _ _ A --simulate artifacts/Models
```

两个独立完整样本共 41 次行动，另有两段提前离场和一段重叠录像。离线核对了局面、牌面和余数。旧版实机日志已有逐张选牌、提交和过牌的画面反馈。0.2 新增导航、连打和故障恢复以离线模拟为主，未完成多局实机验收。不同游戏版本、画面遮挡、非标准宽高比、独占全屏和云端服务延迟仍可能影响识别及输入。

Copyright © 2026 Dr-hydra。自有代码采用 [AGPL-3.0-only](LICENSE)。第三方组件和权重保留各自的许可。原始录像和用户数据不在仓库中。
