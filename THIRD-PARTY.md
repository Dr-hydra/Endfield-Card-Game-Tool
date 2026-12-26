# 第三方组件及数据来源

本项目自有代码由 Dr-hydra 以 [AGPL-3.0-only](LICENSE) 发布。此许可不改变下列组件的授权。项目源码、构建脚本及各版本标签见 [GitHub 仓库](https://github.com/Dr-hydra/Endfield-Card-Game-Tool)。

## 随应用分发

| 组件 | 来源、版本及许可 |
| --- | --- |
| HyperDou-Net 1.0 | © 2026 ysyms。[模型卡及 MIT 标签](https://huggingface.co/ysyms/HyperDou)、[原许可证](licenses/HyperDou.txt)、[参考实现](https://github.com/ysyms/HyperDou/tree/3fb4eb91e401f375e9550fdd7de6428371aa7f7e)。上游 README 另说明用于学术和开源研究。 |
| Microsoft.ML.OnnxRuntime 与 Managed | 1.32.0，CPU，© Microsoft Corporation。[MIT](https://github.com/microsoft/onnxruntime/blob/main/LICENSE)。安装目录含 ONNXRuntime.txt 和 ONNXRuntime-NOTICES.txt。 |
| OpenCvSharp4 及 runtime.win.slim | 4.14.0.20261127，© shimat 及贡献者。[Apache-2.0](licenses/OpenCvSharp.txt)，[源码](https://github.com/shimat/opencvsharp/tree/d8daff7a1f66c08a28f2eaf7971c35fe45843d37)。包含 [OpenCV](https://opencv.org/license/) 精简模块，OpenCV 4.5.0 以后主项目采用 Apache-2.0。内含其他组件保留原许可。 |
| Microsoft.Windows.SDK.NET.Ref | 10.0.19041.57，© Microsoft Corporation。Microsoft.Windows.SDK.NET.dll 和 WinRT.Runtime.dll 由 Windows 目标框架引用引入，见 [SDK 许可](https://aka.ms/WinSDKLicenseURL)、[C#/WinRT MIT 文本](licenses/CsWinRT.txt)。 |
| System.Numerics.Tensors | 9.0.0，© Microsoft Corporation，MIT。安装目录包含该包的许可证和第三方声明。 |
| NAudio.Wasapi 和 NAudio.Core | 2.2.1，© Mark Heath。[MIT](licenses/NAudio.txt)。用于控制游戏进程的 Windows 音频会话。 |
| Microsoft.Windows.CsWin32 | 0.3.259，编译时生成互操作声明，© Microsoft Corporation，[MIT](licenses/CsWin32.txt)。安装目录含相应 NOTICE。 |
| Inno Setup 6 | 安装器由 Jordan Russell 和 Martijn Laan 的 [Inno Setup](https://jrsoftware.org/isinfo.php) 构建，见[许可](licenses/InnoSetup.txt)。简体中文消息来自[上游](https://github.com/jrsoftware/issrc/blob/d65fe00f2fbe05acad95cf810c3b28b5402853a4/Files/Languages/ChineseSimplified.isl)。 |

模型源文件为 [hyperdou_net_v1.0_bf16.pt](https://huggingface.co/ysyms/HyperDou/blob/df1e16ebd09de7054aa8a0fac233fa84932fc71f/hyperdou_net_v1.0_bf16.pt)。构建脚本读取 eval_ema，展开可见历史的注意力计算，导出 ONNX opset 18。能精确还原的参数以 BF16 存储，执行前转换为 FP32。原始训练检查点、仿真器、搜索引擎和训练工具均不随应用分发。

## 音频来源

- `Music` 目录包含三首音乐，曲目编号对应[斗地主音效板](https://jarryherr.github.io/doudizhu-soundboard/)中的紧张对局（`m006.mp3`）、胜利（`m007.mp3`）和失败（`m004.mp3`）。
- `Soundboard` 目录包含来自 [JarryHerr 的斗地主音效板](https://jarryherr.github.io/doudizhu-soundboard/)（[站点仓库](https://github.com/JarryHerr/doudizhu-soundboard)）的 128 个报牌与提示片段、32 个闲聊片段和 7 个牌桌与结算音效。两个目录均随安装版和绿色版分发。音频素材的权利归各自权利人所有，不适用本项目的代码许可。

## 开发与设计参考

- [DouZero](https://github.com/kwai/DouZero/tree/718a5c920bf3361e34178a38f3b80458e176b351) 和 [DouZero-WP 转换件](https://huggingface.co/palemoky/douzero-baselines/tree/57b3914046c2a0877016b8b8830fd07cf5b0ba08/models_onnx/douzero_WP) 标注 Apache-2.0，仅作开发期对照，正式包不含其权重。
- WPF 界面独立绘制，信息层级参考 [endfield-ui-skill](https://github.com/hhikr/endfield-ui-skill)。没有打包该项目的模板、字体、素材或游戏资源。
- 识别特征为本地观测字形经归一化后的数值统计。录像、玩家截图、昵称和 UID 均不随仓库或安装器共享。
- 游戏及其相关商标、美术归各自权利人所有。本工具是独立社区项目，与游戏发行方无隶属关系。
