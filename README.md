<p align="center"><img src="work/Glow/Huangu.png" width="72" alt="光效工作台"></p>
<h1 align="center">光效工作台 · GlowStudio</h1>
<p align="center"><strong>为 Cos 摄影师制作的 Windows 修图软件</strong><br>给假发补一道轮廓光，让雪花落在人物身后，或把漫展场馆变成角色的世界。</p>

<p align="center">
  <a href="https://github.com/cxiaobai123/GlowStudio/releases/download/v5.2.0-preview.1/GlowStudio-Windows-x64.zip"><img width="318" src="docs/media/download.svg" alt="下载 Windows 免安装版 x64"></a>
</p>
<p align="center">Windows 10 / 11 · 64 位 · 约 424 MiB · 开源预览版<br>
<a href="https://github.com/cxiaobai123/GlowStudio/releases/tag/v5.2.0-preview.1">备用下载</a>　·　<a href="#第一次使用">第一次使用</a>　·　<a href="OPEN-EDITION.md">AI 设置指南</a>　·　<a href="https://github.com/cxiaobai123/GlowStudio/issues">反馈问题</a></p>

<p align="center">
  <a href="https://github.com/cxiaobai123/GlowStudio/releases/download/v5.2.0-preview.1/GlowStudio-30s-1080p60.mp4"><img src="docs/media/glowstudio-30s.webp" width="768" alt="30 秒宣传片《从一张场照，到一个世界》：人物蒙版、清理路人、场景合成、实时辉光、虚拟影棚与落雪效果"></a><br>
  <strong>从一张场照，到一个世界</strong>　·　30 秒静音预览　·　<a href="https://github.com/cxiaobai123/GlowStudio/releases/download/v5.2.0-preview.1/GlowStudio-30s-1080p60.mp4">下载有声原片（1080p60）</a>
</p>

## 片里的效果怎么做

| 看这里 | 在工作台里操作 | 需要什么 |
| --- | --- | --- |
| 00:05　分开人物与背景 | 在「蒙版」点「API 人物蒙版」，用画笔补选或擦除边缘 | fal.ai |
| 00:07　去掉路人与灯架 | 在「AI 合成」选「自由涂选」，涂红要清理的地方，点「API 重绘红区」 | fal.ai |
| 00:10　从展馆走进山林 | 在「整图编辑」描述新场景，保留多轮候选，随时回看 | 自选图片编辑 API 或本地模型 |
| 00:14　让霓虹灯泛光 | 在「辉光」调强度和扩散半径，用高光保护留住衣服纹理 | 可离线 |
| 00:18　给人物补光 | 在虚拟影棚拖动光源，调整颜色、强度和范围 | 基础布光可离线，人物分区需蒙版 |
| 00:22　给场景加雪 | 在「特效」选择雪花，调大小、密度和虚化，用蒙版避开人物 | 基础特效可离线 |

片中使用 AI 样片和界面动画演示效果。开源版支持整体人物选区，暂不逐人细分头发与服装。云端服务需要自己的密钥，可能收费，发送照片前请确认授权。

## 第一次使用

1. **[点击下载 GlowStudio-Windows-x64.zip](https://github.com/cxiaobai123/GlowStudio/releases/download/v5.2.0-preview.1/GlowStudio-Windows-x64.zip)**。如果进入发布页，在 **Assets** 下选择这个文件。Source code 是开发者用的源码。
2. 右键选择「全部解压」，打开解压后的文件夹，双击 **CaptureOneGlowV41.exe**。这个文件名用于兼容已有的 Capture One 配方。
3. 拖入照片副本，打开「辉光」试着调节强度。按住空格对照原图，双击滑杆圆点复位。
4. 点「导出」选择格式和位置。整组场照可以保存预设、同步调整，再批量导出。

**基础修图无需安装 Capture One 或 ComfyUI。** 如果想使用云端 AI，打开「设置 → AI 模型」，按[配置指南](OPEN-EDITION.md)添加服务。整图编辑支持 OpenAI、Gemini、千问和兼容接口。人物蒙版、局部重绘和候选超分共用一个 fal.ai 密钥。

## 开发与反馈

安装 .NET 10 SDK 和 PowerShell 7，在 Windows x64 上运行以下命令。首次构建会下载依赖和两个模型。

~~~powershell
pwsh -File ./publish.ps1 -PackageOnly
~~~

构建结果位于 outputs/public。欢迎在 [Issues](https://github.com/cxiaobai123/GlowStudio/issues) 提交建议或问题。请注明 Windows 版本、图片格式、操作步骤和预期效果，避免上传密钥、个人路径或未经许可的照片。

## 许可

自有代码采用 [Apache-2.0](LICENSE)。第三方模型、依赖与素材另有许可，详见[模型说明](MODEL-NOTICES.md)和[实拍素材出处](work/Glow/PhotoLibrary/Sources.md)。
