# 光效工作台 · 开源预览版

## 第一次用

Windows 10/11 x64。把免安装包解压到普通文件夹，双击 CaptureOneGlowV41.exe。这个文件名用于保持 Capture One 配方兼容。程序已包含 .NET 运行时和两个 ONNX 模型（局部修补和景深）。无需注册、购买 API 或安装 Capture One 即可离线修图。

1. 把照片副本拖进工作台，选择辉光或特效，移动滑杆。
2. 按空格对照原图，选择导出副本。Ctrl+O 可以继续加图。
3. 如果 Windows 提示缺少 VCRUNTIME 或 MSVCP，安装微软 [Visual C++ x64 运行库](https://aka.ms/vs/17/release/vc_redist.x64.exe)。

## 可选的云端编辑

进入 AI 合成，选择整图编辑，写下要改的内容，点「API 整图编辑」。例如「保留人物、服装和原场馆，去掉后方路人和灯架」。在弹窗输入自己的密钥，确认接收地址和图片数量。每次只请求一张，按服务商规则计费。发送前重新编码为 sRGB PNG，图像内容本身仍可能包含个人信息。

- [OpenAI](https://developers.openai.com/api/docs/guides/image-generation) 选择有图片编辑权限的 GPT Image 模型。
- [Gemini](https://ai.google.dev/gemini-api/docs/image-generation) 填支持图像输出的模型 ID。
- [千问](https://help.aliyun.com/zh/model-studio/qwen-image-edit-api) 使用百炼同步图片编辑接口。请把地址中的工作空间 ID 和地域换成控制台提供的值。
- 自定义服务填写完整的 OpenAI 兼容图片编辑地址，例如 http://127.0.0.1:8000/v1/images/edits 。支持 multipart 图片上传和 JSON 返回的 b64_json 或 HTTPS 图片链接。仅回环地址接受 HTTP 和空密钥。普通聊天接口无法直接使用。

设置 → AI 模型可以管理配置。默认单次使用，勾选保存后按 Windows 当前用户加密。清除配置只删除本机对应记录。请勿分享本机用户数据目录。上传确认前可取消，提交后停止等待不保证取消服务商计费。云端不自动重试、不自动进入恢复队列。生成结果作为新图层，可隐藏、回到上一轮、继续编辑和导出。服务返回分辨率独立于本机输入分辨率。云端使用 8 位 sRGB，不能保证保留原片全部宽色域信息。

## 不装 ComfyUI 如何使用蒙版、重绘和超分

在「设置 → AI 模型 → fal.ai」输入自己的 [fal 密钥](https://fal.ai/dashboard/keys)。也可在操作时单次填写。三项共用该密钥，按服务商计费，其他整图服务的密钥不通用。使用前先征得照片相关人员同意。

1. 「蒙版 → API 人物蒙版」发送预览副本。检查人物和背景的边界，再用画笔补选或擦除。该通道识别整体主体，不逐人区分脸、发丝和服装。
2. 「AI 合成 → 整图编辑 → 自由涂选」涂红要改的区域，写下期望的内容，点「API 重绘红区」。发送裁剪图、选区和描述。大范围选区可能覆盖全图。用原图对照检查红区外没有被重绘。
3. 在「AI 合成」选中已生成的图层候选，展开超分，选择 2× 或 4K，点「API 超分」。等候选增加后，用「细节对照」查看，再另存合成 TIFF。超分针对图层候选，整图超分请先选整图候选。没有面部选区时面部保护不生效。
4. 上述操作均需确认。取消发送应保持原图与候选不变。发出后取消等待仍可能扣费。断网和密钥失效不会自动改用其他服务。请用测试副本验收。

## 可选的本地 AI

在设置 → AI 模型选择已有 ComfyUI 安装根目录，需包含 .venv/Scripts/python.exe。保留千问、FLUX、RealVisXL、蒙版、局部修复、后台任务和超分原有入口。生成权重、Python 环境、精细蒙版服务与场景识别附加模型需另备。可通过 GLOW_COMFY_HOME 和 GLOW_MASK_MODELS 指定目录。蒙版服务使用本机 8191 端口，启动脚本在 work/Glow/comfy-node。开源包不内置多人及服装分区权重。云端不会自动替代所有本地操作。

## 源码构建

Windows x64 安装 .NET 10 SDK 和 PowerShell 7，在源码根目录运行 `pwsh -File ./publish.ps1 -PackageOnly`。首次构建需要联网还原 NuGet 和下载两个固定版本模型，脚本核对 SHA-256 后打包到 outputs/public。源码包带有 public-edition.flag，保留该文件即可默认走公开构建流程，不更新桌面。Capture One 桥接独立构建。

## 验收建议

1. 未配置 AI 时打开 JPG 和 16 位 TIFF 副本，调色、撤销、导出，检查原文件未改。
2. 用测试图点 API 整图编辑，在确认窗口点否，应不产生任务。再用自己的凭证发送一张，检查新图层、原图对照、第二轮和工程重开。
3. 重启后检查已保存的接口，再清除配置。切回本地生成，确认仍使用原模型。
4. 断网时云端应提示失败，离线工具应仍能使用。

## 开源许可和素材来源
原版软件：光效工作台。制作者：空之白。自有代码采用 GPL-3.0-only，保留署名，详见 LICENSE 和 NOTICE.md。第三方条款详见 MODEL-NOTICES.md，实拍素材清单见 work/Glow/PhotoLibrary/Sources.md 或免安装包中的素材出处.md。