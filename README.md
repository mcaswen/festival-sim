# FestivalSIM：先别上课，过节！

一个 PC VR 原型。戴上头显，站在用 3DGS（3D Gaussian Splatting）从照片还原的真实教室里，挥一挥手，教室就变成圣诞节、万圣节或春节的样子。每个节日有一个专属的小互动：圣诞节伸手碰铃铛，万圣节吹灭南瓜灯，春节用捏合的手势拿起点火道具点鞭炮，引出声音、动画和环境的变化。走完一圈只要几分钟。

节日的样子用 ReGS 照着参考图把重建好的场景整体风格化得到；切换节日、触发互动都靠空手的动作，不拿手柄。

详细的体验、场景和交互见 [原型设计](docs/design/prototype_design.md)，项目缘起见 [开题材料](docs/proposal/)，待办见 [todo.md](todo.md)。

## 技术路线

```text
围着教室拍一圈照片 → 原版 3DGS 训练出写实的日常教室
       ↓ 每个节日画一张风格参考图
ReGS 风格化 → 圣诞、万圣、春节三个版本
       ↓ 导入 Unity
gsplat-unity 渲染高斯 + 叠加可互动的道具与特效 + 手部追踪和麦克风 → OpenXR / SteamVR → 头显
```

- **场景：3DGS。** 3DGS 把场景表示成几十万到几百万个带颜色的半透明椭球（高斯），从照片训练出来，不用建模，就能还原真实空间的细节。

- **节日风格：ReGS**（NeurIPS 2024）。在场景的某个视角上画一张风格参考图，ReGS 把这个风格烘焙进整个 3DGS 场景，从任何角度看都一致。它只改外观、不改几何，所以四个版本在空间上是对齐的，节日之间才能做"从手掌向整个教室扩散"的过渡。

- **重建和风格化的脚本**在 `tools/scene/`，要 NVIDIA 显卡、CUDA 和 conda，用法见 [tools/scene/README.md](tools/scene/README.md)。照片和训练出的场景文件（`.ply` 等）都很大，放在仓库外。

- **在 Unity 里渲染**：Unity 本身画不了 3DGS，用嵌入的插件 gsplat-unity 在 URP 里画；导入 `.ply`、生成查看场景由 `Splat` 模块的工具做。可互动的道具和特效是普通的模型和粒子，叠在 3DGS 场景上。

- **交互**：XR Interaction Toolkit 搭 VR 框架，全程空手。挥手、触碰、捏合这些手的动作，用 HTC 头显的手部追踪（经 XR Hands 读取）或头显摄像头的画面来识别；吹气用头显麦克风。识别具体怎么做还在定：先用 `Recording` 模块的录制程序在 VR 电脑上把这些动作录下来，拿回来离线验证。

## 环境

- Unity 2022.3.62f3c1（URP、OpenXR、XR Interaction Toolkit 3.1）。

- Windows，显卡要支持 DirectX 12。

- Git LFS：图片、模型、DLL 等二进制文件走 LFS。

- 头显：HTC VIVE Pro 或 VIVE Pro 2，经 SteamVR 运行，见 [目标设备](docs/design/target_device.md)。

## 打开项目

1. 克隆仓库，再在仓库里运行 `git lfs pull`，把 LFS 文件拉下来。

2. 子仓库 `external/` 只有跑 3DGS 重建和风格化流程时才需要（`git submodule update --init`），只打开 Unity 工程不用。

3. 导入好的 3DGS 数据不在仓库里：找组员要 `Assets/FestivalSIM/GaussianSplats/` 整个文件夹（连同里面的 `.meta` 文件，还有旁边的 `GaussianSplats.meta`），放到同样的位置。不要自己重新导入，否则场景里对它的引用会断。

4. 用 Unity Hub 打开仓库根目录。第一次打开要导入整个工程，会等比较久。

## 目录

```text
FestivalSIM/
├── Assets/FestivalSIM/          项目自己的内容
│   ├── Scripts/                 代码：Build（打包与全工程设置）、Recording（手势数据录制）、Splat（3DGS 的导入与查看）
│   ├── Scenes/Dev/              开发场景：GestureRecording（录手势数据）、SplatViewer（看 3DGS 场景）
│   ├── Tests/EditMode/          自动测试
│   └── GaussianSplats/          导入好的 3DGS 数据（不在仓库里，见上）
├── Packages/wu.yize.gsplat/     3DGS 渲染插件 gsplat-unity
├── docs/
│   ├── proposal/                开题材料
│   ├── design/                  原型设计、目标设备
│   └── manuals/                 给在 VR 电脑上测试的同学看的手册
├── tools/scene/                 3DGS 重建与风格化的流程脚本
├── external/                    第三方代码（子仓库）：ReGS、原版 3D Gaussian Splatting
└── todo.md                      待办
```

## 第三方代码与许可

| 代码 | 位置 | 许可 |
|---|---|---|
| gsplat-unity v1.4.0 | `Packages/wu.yize.gsplat/` | MIT |
| ReGS | `external/ReGS/`（子仓库） | Gaussian-Splatting License（Inria），只允许非商业的研究和评估用途 |
| 原版 3D Gaussian Splatting | `external/gaussian-splatting/`（子仓库） | 同上 |
| Unity VR 模板的资产、XRI 示例、TextMesh Pro | `Assets/VRTemplateAssets/`、`Assets/Samples/`、`Assets/TextMesh Pro/` | Unity 的相应许可 |
