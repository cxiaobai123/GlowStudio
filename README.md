<p align="center"><img src="work/Glow/Huangu.png" alt="光效工作台" width="96"></p>
<h1 align="center">光效工作台 · GlowStudio</h1>
<p align="center">从一张场照，到一个世界。</p>
<p align="center"><a href="https://github.com/cxiaobai123/GlowStudio/releases/download/v5.2.0-preview.1/GlowStudio-Windows-x64.zip"><strong>下载 Windows 免安装版</strong></a>　·　<a href="https://github.com/cxiaobai123/GlowStudio/releases">版本记录</a>　·　<a href="OPEN-EDITION.md">使用指南</a></p>

光效工作台是为 Cos 摄影师制作的 Windows 修图软件。你可以把漫展照片直接拖进来，压住舞台灯的高光，给假发补一圈轮廓光，再给背景加上飘雪。满意后，把同一套效果用到整组照片上。

## 第一次使用

1. 下载上面的 **GlowStudio-Windows-x64.zip**，右键选择「全部解压」。适用于 Windows 10 / 11 x64。
2. 打开解压后的文件夹，双击 **CaptureOneGlowV41.exe**。保留这个文件名是为了兼容已有的 Capture One 配方。
3. 拖入一张照片副本，打开「辉光」，试着调整强度和扩散半径。按住空格查看原图，双击滑杆圆点复位。
4. 点击「导出」，选好格式和保存位置。第一次建议导出副本。

**基础修图可以离线使用**，无需安装 Capture One、ComfyUI 或注册 AI 服务。网页上的 Code → Download ZIP 下载的是源码。

## 能用它做什么

| 拍摄时遇到的问题 | 可以尝试的工具 |
| --- | --- |
| 舞台灯太硬，衣服上的亮片容易过曝 | 用实时辉光调节发光范围，配合高光保护和直方图 |
| 环境光偏暗，人物缺少轮廓 | 在虚拟影棚中移动光源，调整颜色、强度和范围 |
| 想给画面增加季节感 | 叠加樱花、枫叶或雪花，调整分布、景深和遮挡 |
| 灯架或路人抢镜 | 涂出要清理的区域，局部重绘后对照原图 |
| 同一张照片想试几套场景 | 保留多轮合成候选，回到之前的版本继续改 |
| 一整组照片需要统一风格 | 保存预设、同步调整，批量导出 |

## 可选的 AI 服务

- **整图编辑**支持 OpenAI、Gemini、千问和兼容图片编辑接口。也可以使用自己部署的本地模型。
- **人物蒙版、红区重绘和超分**可用 fal.ai。在「设置 → AI 模型」填写自己的密钥。云端人物蒙版识别整体前景，暂不逐人细分头发和衣服。
- **隐私和费用**　云端操作会向服务商发送图片副本和相关信息，可能产生费用。请先取得被摄者同意，确认服务和发送内容后再提交。

## 开发与反馈

安装 .NET 10 SDK 和 PowerShell 7，在 Windows x64 上运行以下命令。首次构建会下载依赖和两个模型。

~~~powershell
pwsh -File ./publish.ps1 -PackageOnly
~~~

构建结果位于 outputs/public。欢迎在 [Issues](https://github.com/cxiaobai123/GlowStudio/issues) 提交建议或问题。请注明 Windows 版本、图片格式、操作步骤和预期效果，避免上传密钥、个人路径或未经许可的照片。

## 许可

自有代码采用 [Apache-2.0](LICENSE)。第三方模型、依赖与素材另有许可，详见[模型说明](MODEL-NOTICES.md)和[实拍素材出处](work/Glow/PhotoLibrary/Sources.md)。
