<p align="center"><img src="docs/media/cover.webp" width="100%" alt="光效工作台 GlowStudio · 从一张场照，到一个世界"></p>

<p align="center"><strong>为 Cos 摄影师打造的 Windows 后期工作台</strong><br>给人物补光，为场景加雪，或用 AI 清掉展馆里的路人和灯架。</p>

<p align="center">
  <a href="https://github.com/cxiaobai123/GlowStudio/releases/download/v5.2.1-preview.1/GlowStudio-Windows-x64.zip"><img width="318" src="docs/media/download.svg" alt="下载 Windows 免安装版 x64"></a>　<a href="GUIDE.md"><img src="docs/media/guide.svg" width="186" alt="使用说明"></a>
</p>
<p align="center">Windows 10 / 11 · 64 位 · 约 424 MiB · 开源预览版<br>
<a href="https://github.com/cxiaobai123/GlowStudio/releases">全部版本</a>　·　<a href="#修图前后">修图前后</a>　·　<a href="#特效画廊">特效画廊</a>　·　<a href="#第一次使用">第一次使用</a>　·　<a href="OPEN-EDITION.md">连接 AI</a>　·　<a href="https://github.com/cxiaobai123/GlowStudio/issues">反馈问题</a></p>

<p align="center">
  <a href="https://github.com/cxiaobai123/GlowStudio/releases/download/v5.2.0-preview.1/GlowStudio-30s-1080p60.mp4"><img src="docs/media/glowstudio-30s.webp" width="100%" alt="30 秒宣传片《从一张场照，到一个世界》：人物蒙版、清理路人、场景合成、实时辉光、虚拟影棚与落雪效果"></a><br>
  <strong>从一张场照，到一个世界</strong>　·　30 秒静音预览　·　<a href="https://github.com/cxiaobai123/GlowStudio/releases/download/v5.2.0-preview.1/GlowStudio-30s-1080p60.mp4">下载有声原片（1080p60）</a>
</p>

## 修图前后

### 同一张场照，保留展馆或走进山林

![白发剑士在漫展原片、清除路人后和换成山林石阶后的并排对比](docs/media/journey.webp)

**只想清场**　打开「AI 合成 → 自由涂选」，涂红路人和灯架，点「API 重绘红区」。留下墙面、地面和现场光线作为参考。

**想换场景**　切到「整图编辑」，描述角色要去的地方。可以从这一句开始。

> 保留人物的五官、发丝、服装纹样和握剑姿势。背景换成清晨的山林石阶，阳光从右上方穿过树梢，在白发边缘留下一道暖光。

### 让霓虹亮起来，保留盔甲纹理

![蓝色霓虹人像对比，右侧开启辉光后肩甲和灯带周围出现柔和光晕](docs/media/light.webp)

在「辉光」里先调发光阈值（多亮才发光），让灯带和金属反光先亮起来。再慢慢加大扩散半径。脸上也起雾时，试着提高阈值。按住空格随时看原图。

## 特效画廊

### 一处山林，三个季节

![同一场景中的樱吹雪、枫林落日和冬日逆光三种效果](docs/media/seasons.webp)

在「特效」里选一个组合预设，再调大小、密度和虚化。想让雪落在身后，用蒙版（指定生效范围）避开人物。想让近处的花瓣更清晰，把虚化调低。

### 让烛火延伸到镜头前

![烛光宫殿人像与叠加战斗余烬后的前后对比](docs/media/embers.webp)

用「虚拟影棚」把暖色灯移到发梢一侧，再叠加「战斗余烬」。让几颗火星靠近镜头，注意避开眼睛和面部。

*以上为宣传片 AI 样片与效果示意。视频含界面动画，实际生成结果随模型、照片和提示词而变化。*

## 哪些功能可以离线用？

API 是连接外部服务的入口。密钥相当于密码，请勿分享。

| 想做什么 | 需要准备 |
| --- | --- |
| 实时辉光、虚拟布光、基础特效、画笔蒙版、批量导出 | 解压即可使用，无需注册 |
| AI 整图改场景 | 自备 OpenAI、Gemini、千问或兼容接口，亦可配置 ComfyUI（在自己电脑上运行 AI 的工具） |
| 选出人物、重画涂红区域、超分（放大生成图） | 自备 fal.ai 密钥 |

开源版的 API 人物蒙版选取整体人物，可用画笔补选或擦除，暂不支持逐人细分头发与服装。云端处理会向所选服务发送图片，可能收费。请先确认照片授权。[查看 AI 配置指南](OPEN-EDITION.md)

## 第一次使用

1. **[点击下载 GlowStudio-Windows-x64.zip](https://github.com/cxiaobai123/GlowStudio/releases/download/v5.2.1-preview.1/GlowStudio-Windows-x64.zip)**。如果进入发布页，在 **Assets**（下载文件）下选择这个文件。Source code 是开发者用的源码。
2. 右键选择「全部解压」，打开解压后的文件夹，双击 **CaptureOneGlowV41.exe**。这个文件名用于兼容已有的 Capture One 配方。
3. 拖入照片副本，打开「辉光」试着调节强度。按住空格对照原图，双击滑杆圆点复位。
4. 点「导出」选择格式和位置。整组场照可以保存预设、同步调整，再批量导出。

**无需安装 Capture One。** 如需使用 AI，打开「设置 → AI 模型」选择服务。

## 第一次打开

直接双击程序，屏幕中央会出现「使用说明」。关掉后，按 **Ctrl + 逗号** 打开设置，点「使用说明」就能再看。离线也能读压缩包里的 **开始使用.txt**。

| 我想做什么 | 从这里开始 |
| --- | --- |
| 先看修图效果 | 拖入照片 → 辉光 → 调强度 → 按住空格对比 |
| 给脸侧补一点光 | 虚拟影棚 → 把灯拖到人物侧面 → 降低强度 |
| 处理整套照片 | 先修一张 → 保存预设（记住这组参数）→ 同步调整 → 批量导出 |

## 常见问题

<details>
<summary>下载后找不到程序？</summary>

选 Windows x64 的 ZIP 压缩包，右键「全部解压」。如果只有代码文件，你可能下载了 Source code（源代码）。[返回下载页](https://github.com/cxiaobai123/GlowStudio/releases/tag/v5.2.1-preview.1)

</details>

<details>
<summary>打开时提示缺少 VCRUNTIME 或 MSVCP？</summary>

安装[微软运行库（程序需要的系统组件）](https://aka.ms/vs/17/release/vc_redist.x64.exe)，再打开工作台。

</details>

<details>
<summary>照片会上传吗？颜色会变化吗？</summary>

基础修图可以在本机完成。使用云端 AI 时，照片会发给所选服务。云端使用 8 位 sRGB（常见网络图片的色彩范围），可能丢失部分鲜艳颜色。请保留原始文件，单独导出副本。

</details>

## 开发与反馈

安装 .NET 10 SDK 和 PowerShell 7，在 Windows x64 上运行以下命令。首次构建会下载依赖和两个模型。

~~~powershell
pwsh -File ./publish.ps1 -PackageOnly
~~~

构建结果位于 outputs/public。欢迎在 [Issues](https://github.com/cxiaobai123/GlowStudio/issues) 提交建议或问题。请注明 Windows 版本、图片格式、操作步骤和预期效果，避免上传密钥、个人路径或未经许可的照片。

## 许可

自有代码采用 [Apache-2.0](LICENSE)。第三方模型、依赖与素材另有许可，详见[模型说明](MODEL-NOTICES.md)和[实拍素材出处](work/Glow/PhotoLibrary/Sources.md)。
