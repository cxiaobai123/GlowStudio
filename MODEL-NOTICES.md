# 光效工作台 · 模型与分发说明

光效工作台自有代码按 [GPL-3.0-only](LICENSE)（[原版署名](NOTICE.md)） 发布。第三方依赖、模型、素材和商标遵循各自的许可。

## 开源候选包内的模型

- [Carve / LaMa ONNX](https://huggingface.co/Carve/LaMa-ONNX/tree/c3c0c9e468934d62e79c329e35d82dd09ff8c444) 用于局部修补。[模型卡](https://huggingface.co/Carve/LaMa-ONNX) 标注 Apache-2.0。[原项目](https://github.com/advimman/lama)。
- [onnx-community / Depth Anything V2 Small](https://huggingface.co/onnx-community/depth-anything-v2-small/tree/4472b7362082ad9968fee890ca0f1e5aca36b93d) 用于景深。[模型卡](https://huggingface.co/onnx-community/depth-anything-v2-small) 和 [上游 Small](https://huggingface.co/depth-anything/Depth-Anything-V2-Small-hf) 标注 Apache-2.0。其他规格需分别核对。

程序内嵌上述 ONNX 文件，下载版本和校验值见 publish.ps1。许可全文见 Apache-2.0-models.txt。实拍素材清单和第三方库声明另附。公开前仍需复核模型来源及署名、第三方依赖、图标和素材权利。

## 排除的本地模型

- [Xenova 服装分区](https://huggingface.co/Xenova/segformer_b2_clothes) 的[上游模型卡](https://huggingface.co/mattmdjaga/segformer_b2_clothes) 指向 [NVIDIA SegFormer 许可](https://github.com/NVlabs/SegFormer/blob/master/LICENSE)，用途限研究或评估。开源包排除此权重。商业修图请勿依赖这项本地模型，需另获授权或替换。
- [mobilint YOLOv8s-seg](https://huggingface.co/mobilint/YOLOv8s-seg) 标为 AGPL-3.0。[Ultralytics 许可说明](https://www.ultralytics.com/license)。不纳入开源版分发包。重新捆绑前需处理相应开源义务或另获授权。
- [Qwen-Image 2.1](https://huggingface.co/Qwen/Qwen-Image-2.1) 使用研究许可。[FLUX.2 Klein Base 4B](https://huggingface.co/black-forest-labs/FLUX.2-klein-base-4B) 标注 Apache-2.0。两者、配套编码器、其他本地模型、ComfyUI 及用户的第三方提示词库均不随包分发。实际使用的转换文件需单独核查。

## 云端服务

[BiRefNet](https://fal.ai/models/fal-ai/birefnet/api)、[FLUX Fill](https://fal.ai/models/fal-ai/flux-pro/v1/fill/api) 和 [Real-ESRGAN](https://fal.ai/models/fal-ai/esrgan/api) 由 fal 托管。接口与本地再分发权重适用不同条款，商用、费用、照片留存及输出使用遵循对应服务协议。只发送已获得许可的照片。此清单是发布前筛查，不能替代正式法律意见。

