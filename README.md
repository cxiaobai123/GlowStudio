<p align="center"><img src="docs/media/cover.webp" width="100%" alt="光效工作台 GlowStudio · 从一张场照，到一个世界"><br><sub>照片为AI生成，仅供参考。</sub></p>

<h1 align="center">光效工作台 · GlowStudio</h1>
<p align="center"><strong>给 Cos 摄影师的 Windows 修图工具</strong><br>从漫展清场、人物补光到飘雪和换景，在同一张照片上接着修。</p>

<p align="center">
<img alt="开源预览版 5.3.1" src="https://img.shields.io/badge/preview-5.3.1-9be3dc?style=flat-square">
<img alt="Windows 10 和 11 x64" src="https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-9ebaff?style=flat-square">
<a href="LICENSE"><img alt="GPL-3.0-only" src="https://img.shields.io/badge/license-GPL--3.0--only-b7a7ff?style=flat-square"></a>
</p>
<p align="center">
<a href="https://github.com/cxiaobai123/GlowStudio/releases/download/v5.3.1-preview.1/GlowStudio-Windows-x64.zip"><img width="318" src="docs/media/download.svg" alt="下载 Windows 免安装版 x64"></a>　<a href="https://cxiaobai123.github.io/GlowStudio/"><img src="docs/media/guide.svg" width="186" alt="使用说明 · 44 篇可搜索教程"></a>
</p>

<p align="center">约 431 MiB　·　解压即用　·　基础修图可离线　·　云端 AI 需自备服务<br>
<a href="#快速开始">安装步骤</a>　 /　<a href="#工作区">界面导览</a>　 /　<a href="#修图前后">修图前后</a>　 /　<a href="#特效画廊">特效画廊</a>　 /　<a href="#连接-ai">连接 AI</a>　 /　<a href="#常见问题">常见问题</a>　 /　<a href="https://github.com/cxiaobai123/GlowStudio/releases">全部版本</a></p>

## 30 秒看完一张场照的变化

<p align="center"><a href="https://github.com/cxiaobai123/GlowStudio/releases/download/v5.3.1-preview.1/GlowStudio-30s-1080p60.mp4"><img width="100%" src="docs/media/glowstudio-30s.webp" alt="从展馆清场、山林换景、霓虹辉光到雪花叠加的 30 秒宣传片"></a><br><sub>照片为AI生成，仅供参考。</sub><br>上方为静音预览，含界面动画　·　<a href="https://github.com/cxiaobai123/GlowStudio/releases/download/v5.3.1-preview.1/GlowStudio-30s-1080p60.mp4">下载有声原片 · 1080p60</a></p>

| 想做什么 | 从哪里开始 | 需要联网吗 |
| --- | --- | --- |
| 人物逆光，脸太暗 | [虚拟影棚补光](https://cxiaobai123.github.io/GlowStudio/#studio) | 可离线 |
| 灯牌太抢眼，脸上也泛白 | [收住辉光范围](https://cxiaobai123.github.io/GlowStudio/#fog) | 可离线 |
| 假发和背景混在一起 | [加轮廓光](https://cxiaobai123.github.io/GlowStudio/#lights) | 可离线 |
| 想让雪落在人物后面 | [给特效加遮挡](https://cxiaobai123.github.io/GlowStudio/#effects) | 手动画笔可离线 |
| 去掉路人、灯架和摄影包 | [涂选后局部重绘](https://cxiaobai123.github.io/GlowStudio/#cleanup) | 示例使用 fal.ai |
| 给整套照片统一风格 | [保存风格](https://cxiaobai123.github.io/GlowStudio/#style) → [批量导出](https://cxiaobai123.github.io/GlowStudio/#batch) | 可离线 |

## 快速开始

1. **[下载 Windows 免安装包](https://github.com/cxiaobai123/GlowStudio/releases/download/v5.3.1-preview.1/GlowStudio-Windows-x64.zip)**。文件名是 `GlowStudio-Windows-x64.zip`。发布页中的 Source code 是给开发者的源码。
2. 右键压缩包，选「全部解压」。双击 **CaptureOneGlowV41.exe**。这个文件名为兼容已有的 Capture One 配方保留。
3. 拖入一张照片副本，打开「快修 → 自动起调」。按住空格看原图，松开看效果。
4. 点「导出」，先把 JPG 副本存到新文件夹。想明天接着修，记得再保存工程。

> **第一次直接启动**会显示上手说明。以后点「设置 → 帮助中心」，或点当前工具旁的 **?**。断网时还可以打开解压目录中的 `帮助中心/index.html`。

## 工作区

<p align="center"><a href="https://cxiaobai123.github.io/GlowStudio/#layout"><img src="docs/steps/main.webp" width="100%" alt="开源版工作区实机界面，点击查看带箭头的操作图解"></a><br><sub>光效工作台 5.3.0 开源版界面 · 照片为AI生成，仅供参考。</sub></p>

**跟着黄框操作**　[第一次修图](https://cxiaobai123.github.io/GlowStudio/#start) · [清理路人](https://cxiaobai123.github.io/GlowStudio/#cleanup) · [修正人物选区](https://cxiaobai123.github.io/GlowStudio/#brush) · [批量导出](https://cxiaobai123.github.io/GlowStudio/#batch)

点步骤切换截图，点截图放大。不同屏幕下按钮位置会有变化，请以按钮名称为准。

左边点照片决定**现在修哪张**，勾选决定**这次批量处理哪些**。右侧八个工具区各有独立教程。

| 工具 | 适合解决的问题 | 先试这一步 |
| --- | --- | --- |
| [快修](https://cxiaobai123.github.io/GlowStudio/#quick) | 一组场照不知道从哪开始 | 选代表照片自动起调，再保存风格 |
| [AI 合成](https://cxiaobai123.github.io/GlowStudio/#ai) | 清理展馆或重做场景 | 先决定改局部还是改整张 |
| [辉光](https://cxiaobai123.github.io/GlowStudio/#glow) | 灯光太硬、轮廓缺少光感 | 调整发光阈值（多亮才发光） |
| [特效](https://cxiaobai123.github.io/GlowStudio/#effects) | 想加雪花、落叶、火星 | 从画廊选择，再调密度和虚化 |
| [人像](https://cxiaobai123.github.io/GlowStudio/#portrait) | 皮肤色块明显，妆容需要保留 | 放大脸颊，小幅磨皮 |
| [蒙版](https://cxiaobai123.github.io/GlowStudio/#mask) | 只想改背景或保护脸 | 指定生效区域，用画笔补选 |
| [色彩](https://cxiaobai123.github.io/GlowStudio/#color) | 舞台灯让衣服失去纹理 | 分别看红、绿、蓝的亮度分布 |
| [镜头](https://cxiaobai123.github.io/GlowStudio/#lens) | 补光、颗粒、运动拖影 | 展开虚拟影棚，点击画面放灯 |

## 修图前后

### 01　清场和换景，选对第一步

<p align="center"><img width="100%" src="docs/media/journey.webp" alt="白发剑士从展馆原片到清场，再到山林石阶"><br><sub>照片为AI生成，仅供参考。</sub></p>

**想留下原场馆**　选「AI 合成 → 整图编辑 → 自由涂选」。只涂红路人和灯架，避开人物发梢、墙上的标志和地面接缝。配置 fal.ai 后点「API 重绘红区」。

> 移除涂选范围内的路人和摄影器材。延续原墙面的颜色、地砖走向和现场灯光，补齐遮挡处。

**想换成角色的世界**　选整图编辑。先写需要保留的细节，再描述场景和光线。

> 保留人物五官、服装纹样和握剑姿势。背景换成清晨的山林石阶，阳光从右上方穿过树梢，在白发边缘留下一道暖光。

整图生成可能改变人物。先对照眼睛、手指和道具，再决定是否继续。[怎样写提示词](https://cxiaobai123.github.io/GlowStudio/#prompt) · [清场教程](https://cxiaobai123.github.io/GlowStudio/#cleanup)

### 02　让霓虹亮起来，保留盔甲纹理

<p align="center"><img width="100%" src="docs/media/light.webp" alt="霓虹人像开启辉光前后，灯带和肩甲边缘出现光晕"><br><sub>照片为AI生成，仅供参考。</sub></p>

| 看到的情况 | 调这里 |
| --- | --- |
| 脸和白衣一起发光 | 提高发光阈值，让更亮的区域才发光 |
| 灯带光晕太宽 | 收小扩散半径（光散开的距离） |
| 只有眼睛或脸颊太亮 | 用保护画笔涂过需要保护的地方 |
| 想只做 AI 合成 | 把辉光强度降到零，保留生成图层的强度 |

[辉光入门](https://cxiaobai123.github.io/GlowStudio/#glow) · [保护脸部](https://cxiaobai123.github.io/GlowStudio/#protect) · [单独关闭辉光](https://cxiaobai123.github.io/GlowStudio/#off)

### 03　给假发和服装补光

打开「镜头 → 虚拟影棚」。先观察鼻影和衣褶，判断现场光从哪里来。

1. 勾选「点击放灯」，在画面里点击，再拖圆环调整位置。
2. 从低强度开始补光，让脸部保留明暗变化。
3. 根据现场光线调整冷暖和照射范围，观察发梢和肩线。

[跟着箭头调整补光](https://cxiaobai123.github.io/GlowStudio/#lights)

### 04　放大看肤色、发丝和衣料

- **人像**　先减少色块，再恢复少量细小纹理。对照睫毛和妆面，防止磨皮过度。
- **蒙版**　用画笔修正漏选的假发和衣摆。云端人物蒙版识别整体人物，暂不逐人细分头发、脸和服装。
- **色彩**　直方图把暗部到亮部从左向右排开。检查红色舞台灯时，单独看红通道，避免红衣变成一整块。

[磨皮与纹理](https://cxiaobai123.github.io/GlowStudio/#portrait) · [修选区边缘](https://cxiaobai123.github.io/GlowStudio/#brush) · [看懂直方图](https://cxiaobai123.github.io/GlowStudio/#color)

## 特效画廊

### 一处山林，三个季节

<p align="center"><img width="100%" src="docs/media/seasons.webp" alt="樱吹雪、枫林落日和冬日逆光三种场景"><br><sub>照片为AI生成，仅供参考。</sub></p>

| 风格 | 建议从这里调 |
| --- | --- |
| 樱吹雪 | 花瓣绕开眼睛，脸旁留一点空白 |
| 枫林落日 | 减少大叶片，按光线方向调整分布 |
| 冬日逆光 | 远处的雪小而密，前景只留少量大雪花 |

需要清楚的叶脉和花瓣时，把「整组虚化」往清晰一侧拖。想让近景更柔和，再慢慢增加虚化。[景深与虚化](https://cxiaobai123.github.io/GlowStudio/#petals)

### 把烛光延伸到镜头前

<p align="center"><img width="100%" src="docs/media/embers.webp" alt="烛光宫殿加入战斗余烬前后的对比"><br><sub>照片为AI生成，仅供参考。</sub></p>

「快修 → 特效画廊」选择战斗余烬，再点「＋ 叠加单层」。先定主要效果，第二层只补一点气氛。选中要改的那一层，再调大小、强度和遮挡。

[叠加特效](https://cxiaobai123.github.io/GlowStudio/#layers) · [烛光与火星](https://cxiaobai123.github.io/GlowStudio/#embers) · [让雪落在身后](https://cxiaobai123.github.io/GlowStudio/#effects)

## 多轮合成与高清放大

**清场 → 选择满意结果 → 换景 → 放大细节 → 导出**

- **候选**就是一次生成得到的备选照片。点顶部「AI 任务」查看进度和待选结果。
- **图层**是叠在原图上的结果。隐藏它就能对照，回到上一轮还可以改提示词重新生成。
- **超分**是推算细节并放大图片。选中生成候选，展开超分，选择 2× 或 4K，再点「API 超分」。放大后检查眼睛和发丝。

超分无法保证找回丢失的纹理。局部候选只放大对应部分，整张放大请先选整图候选。

[查看任务](https://cxiaobai123.github.io/GlowStudio/#jobs) · [回到上一轮](https://cxiaobai123.github.io/GlowStudio/#round) · [放大到 4K](https://cxiaobai123.github.io/GlowStudio/#upscale)

## 连接 AI

**不使用 AI 也能修图。** 需要联网生成时，在「设置 → AI 模型」添加服务。API 是连接服务的入口，密钥相当于密码。

| 方式 | 可做什么 | 需要准备 |
| --- | --- | --- |
| OpenAI、Gemini、千问 | 整图编辑、换景 | 有图片编辑权限的账号和密钥 |
| 兼容图片编辑接口 | 接入其他图片服务 | 完整地址、模型名称和凭证 |
| fal.ai | 整体人物蒙版、红区重绘、候选超分 | 单独的 fal.ai 密钥 |
| 本地 ComfyUI | 在自己电脑运行生成流程 | 另装程序、模型和相应依赖 |

**照片与费用**　云端会按操作发送预览图、局部画面或整张照片。请确认有权上传，先查看服务商收费和保存规则。提交后停止等待仍可能扣费。

[如何选服务](https://cxiaobai123.github.io/GlowStudio/#api) · [本地部署入口](https://cxiaobai123.github.io/GlowStudio/#local) · [详细配置和限制](OPEN-EDITION.md)

## 从单张到整套

| 工作 | 操作 |
| --- | --- |
| 统一风格 | 先修代表照片，保存风格，再对同一光线下的照片同步参数 |
| 连续选择 | 按住 Shift 点击区间末尾，Ctrl + Shift 可追加区间 |
| 零散选择 | 按住 Ctrl 逐张点击，导出前确认勾选数 |
| 中途停工 | 保存工程，保留图片副本与编辑轮次。分享成片时只发导出结果 |
| Capture One 往返 | 先用副本配置外部编辑；批量处理可在「Capture One 接入」设置单独收图目录 |

[批量处理](https://cxiaobai123.github.io/GlowStudio/#batch) · [工程保存与恢复](https://cxiaobai123.github.io/GlowStudio/#project) · [Capture One 接入](https://cxiaobai123.github.io/GlowStudio/#capture)

## 文件与色彩

**可尝试打开**　TIFF、JPEG、PNG、WebP、PSD、HEIF、AVIF、JPEG XL。特殊编码或多图层文件可能存在限制，打开 PSD 不代表可往返编辑所有图层。

| 用途 | 推荐格式 | 原因 |
| --- | --- | --- |
| 发社交平台 | JPG | 文件较小，方便分享 |
| 保存无损图片 | PNG | 压缩级别影响速度和体积 |
| 继续精修 | TIFF | 适合高精度照片，建议保留原文件 |

**ICC** 是告诉软件怎样解释颜色的配置信息。「核对 TIFF」可以比较两份 16 位 RGB TIFF 的颜色配置和像素。云端使用 8 位 sRGB（常见网页色彩范围），可能损失原图的一部分颜色。

[颜色不一致怎么办](https://cxiaobai123.github.io/GlowStudio/#icc) · [核对 TIFF](https://cxiaobai123.github.io/GlowStudio/#tiff) · [导出格式怎么选](https://cxiaobai123.github.io/GlowStudio/#export)

## 系统要求与快捷键

| 项目 | 说明 |
| --- | --- |
| 系统 | Windows 10 / 11，64 位 x64 |
| 免安装版 | 自带运行环境、局部修补和景深模型。无需预装 Photoshop、Capture One 或 ComfyUI |
| 本地生成 | 不附带大型生成模型。所需显存和磁盘空间取决于模型及输出尺寸 |
| 高分辨率照片 | 拖动卡顿时先降低预览质量，精修时再放大核对 |

| 操作 | 按键 | 操作 | 按键 |
| --- | --- | --- | --- |
| 添加照片 | Ctrl + O | 对照原图 | 按住空格 |
| 撤销 | Ctrl + Z | 重做 | Ctrl + Y |
| 打开设置 | Ctrl + 逗号 | 查看快捷键 | F1 |
| 恢复单项默认 | 双击滑杆圆点 | 微调 | 按住 Shift 拖动 |

[修改快捷键](https://cxiaobai123.github.io/GlowStudio/#settings) · [调整预览质量](https://cxiaobai123.github.io/GlowStudio/#preview)

## 常见问题

<details>
<summary>第一次打开没有看到说明？</summary>

通过文件或 Capture One 送图时会跳过欢迎页。直接启动程序，或随时点击主窗口左下的「帮助中心」。

</details>

<details>
<summary>软件打不开，提示缺少 VCRUNTIME 或 MSVCP？</summary>

请先全部解压，再安装[微软运行库（程序需要的系统组件）](https://aka.ms/vs/17/release/vc_redist.x64.exe)。

</details>

<details>
<summary>能换景，为什么人物蒙版还是不能用？</summary>

整图服务的密钥不能通用。人物蒙版、局部重绘和候选超分需要单独配置 fal.ai。[查看设置步骤](https://cxiaobai123.github.io/GlowStudio/#fal)

</details>

<details>
<summary>AI 生成结束却看不到变化？</summary>

切回效果视图，确认已选中新候选、图层可见、强度大于零。[逐步排查](https://cxiaobai123.github.io/GlowStudio/#noresult)

</details>

<details>
<summary>修好的照片可以直接分享吗？需要给作者署名吗？</summary>

软件许可不要求为导出照片添加水印。请另行确认照片、素材和所用 AI 服务的使用权限。

</details>

## 帮助与反馈

[在线帮助中心](https://cxiaobai123.github.io/GlowStudio/) 收录 44 篇分步图解，配有 31 张开源版界面截图和局部截图，可搜索「去路人」「假发」「打不开」。悬停或点带虚线的术语，就能看到解释。离线阅读请打开免安装包内的 `帮助中心/index.html`。

[反馈问题](https://github.com/cxiaobai123/GlowStudio/issues) 时请写明 Windows 版本、图片格式、操作步骤和实际结果。请勿附上密钥、个人目录或未经同意的照片。

## 下一步与参与方式

优先收集三类反馈，作为后续迭代参考。

- 哪些舞台灯光下，肤色或衣服纹理容易失真？
- 哪些特效最容易穿过人物，或与背景光线不一致？
- 哪一步批量操作最耗时间？

欢迎修正文档、补充可公开的演示案例或提交代码改动。新功能请说明使用场景、操作入口和依赖许可。

<details>
<summary>开发者 · 从源码构建 Windows 开源版</summary>

安装 .NET 10 SDK 和 PowerShell 7，在源码根目录执行。首次构建会下载依赖和两份固定版本的模型。

~~~powershell
pwsh -File ./publish.ps1 -PackageOnly
pwsh -File ./pack-open.ps1 -BinaryOnly -OutputDirectory ./outputs
~~~

程序位于 `outputs/public`。帮助中心源码位于 [docs/index.html](docs/index.html)。

</details>

## 作者与许可

**原版软件：光效工作台　·　制作者：空之白**

自 5.3.0 开源预览版起，自有程序采用 [GPL-3.0-only](LICENSE)（仅 GPL 第 3 版）。允许学习、修改和商用。再发布时请保留[原版署名](NOTICE.md)，按许可提供对应源码。历史 Apache-2.0 版本保留原许可。

感谢 Magick.NET、ONNX Runtime、LaMa 和 Depth Anything V2 等项目。各模型、库及摄影素材保留各自条款。[模型与服务](MODEL-NOTICES.md) · [实拍素材来源](work/Glow/PhotoLibrary/Sources.md) · [第三方声明](notices)
