# Endfield Card Game Tool

面向 Windows 的「环带斗牌」斗地主悬浮助手。计划通过可见画面识别手牌和公开出牌，在透明叠加层显示记牌、推荐与操作状态。

**开发阶段**　当前仓库包含规格书、两局样本标注、可独立测试的 C# 云端决策库和 Inno Setup 安装脚本。尚无可运行的游戏助手或安装包。视觉识别、叠加层、本地模型集成和自动出牌待实现。

## 设计与样本

- [需求、技术方案和验收场景](Skydive/斗地主悬浮助手规格书-v2.md)
- [两局共 41 次公开行动的人工标注](Skydive/斗地主回放标注.json)，不含录像
- 计划采用一个 Windows x64 安装器，预置本地模型和推理库，使用系统的 .NET 10 Desktop Runtime x64。首版本地使用 CPU。云端单独配置，两种模式不自动互换。

## 云端决策库

[CloudDecisionClient](src/Endfield.CardGame.Cloud/CloudDecisionClient.cs) 接收已确认的牌局、合法动作和剩余决策时间，支持 Chat Completions 和 Responses。服务端需支持严格 JSON Schema。动作编号从 1 开始，空数组表示过牌。返回值携带本地请求 ID 及所选牌，不执行鼠标输入。

调用方为每次决策分配新的 ID，局面变化时取消旧请求，执行前再次核对返回 ID 与当前快照。使用可信的 HTTPS 端点和调用者自己的密钥。不要把凭据放进仓库。

安装 .NET 10 SDK 后，在仓库根目录执行

```powershell
dotnet test tests/Endfield.CardGame.Cloud.Tests -c Release
```

测试使用模拟 HTTP 处理器，不需要 API 密钥或游戏。首次还原 NuGet 依赖需要访问软件源或已有本地缓存。

## 打包

[安装脚本](installer/Endfield.CardGame.iss) 面向 Inno Setup 6。待桌面项目就绪后，把依赖框架的 win-x64 发布目录放在 `artifacts/publish/`，其中应含 `Endfield.CardGame.exe`、`Models/`、依赖库和第三方许可声明。用 ISCC 编译脚本，产物位于 `artifacts/installer/`。

## 许可

Copyright © 2026 Dr-hydra. 自有代码采用 [GNU AGPL v3.0 only](LICENSE)。第三方组件和权重沿用各自的许可证。当前仓库未分发模型权重。
