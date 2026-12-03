# tools/scene：3DGS 重建与 ReGS 风格化的流程脚本

属于 scene 模块，规划见 `docs/plans/scene/regs_reproduction/`。脚本在 Windows 开发机上运行（PowerShell 5.1 加 conda 环境 `regs`）；工作副本、数据、产出和日志都在仓库外的数据目录里。

## 前提

- Windows，NVIDIA 驱动，CUDA 12.8 工具包。

- VS 2022，装有 MSVC 14.38 工具集（编译两个 CUDA 扩展用）。

- miniconda，默认在用户目录的 `miniconda3`；装在别处时先设环境变量 `CONDA_EXE`。

- 数据目录、环境位置、VS 路径与这台开发机不同时，改 `scene_env.ps1` 开头几行。

## 文件

| 文件 | 做什么 |
|---|---|
| `scene_env.ps1` | 共享配置：路径、钉住的第三方提交、环境变量、记日志和调用命令的辅助函数；其余 `.ps1` 都先加载它 |
| `requirements-regs.txt` | 环境里要装的包 |
| `requirements-regs.lock.txt` | 跑通后导出的完整版本，重建时对照 |
| `setup_env.ps1` | 建 conda 环境 `regs`，装包，核对 PyTorch 能用 GPU |
| `prepare_work.ps1` | 建两份工作副本：克隆、检出钉住的提交、打补丁、编译两个 CUDA 扩展 |
| `smoke_test.py` | 冒烟测试：环境、两个扩展的前向和反向、两份工作副本里的脚本能导入 |
| `fetch_data.py` | 下载并整理 LLFF flower 和 Ref-NPR 的参考图，检查两边都读得出，写数据清单；`--verify` 按清单重算哈希 |
| `run_flower.ps1` | 跑 flower 流程的一步（`3dgs`、`ref`、`regs`、`render`），每步按退出码、产物和日志里的结束标记判断成败 |
| `make_ref_view.py` | 由 `run_flower.ps1 -Step ref` 调用：重建 ReGS 要的参考视角，渲染螺旋路径的每一帧和参考图比边缘，留下对齐检查图 |
| `check_flower.py` | 由 `run_flower.ps1` 调用，检查每一步的产物：训练日志的结束标记和 PSNR、ReGS 能否读入检查点、参考视角对不对得上、渲染图齐不齐 |
| `patches/` | 对第三方代码的全部改动，按仓库分目录 |

## 怎么跑

在 PowerShell 里进入本目录：

1. 建环境：`powershell -ExecutionPolicy Bypass -File setup_env.ps1`。最后一行是 `SETUP_ENV_DONE`。

2. 建工作副本并编译：`powershell -ExecutionPolicy Bypass -File prepare_work.ps1`。
   - 默认从本仓库的 `external/ReGS`、`external/gaussian-splatting` 克隆，这两个子仓库要先初始化：`git submodule update --init external/ReGS external/gaussian-splatting`。
   - 也可以用 `-ReGSSource`、`-GaussianSplattingSource` 指定 Git bundle 或别处的克隆。
   - 工作副本已存在时加 `-Force` 删掉重建。
   - 最后一行是 `PREPARE_WORK_DONE`。

3. 冒烟测试：先 `. .\scene_env.ps1`，再 `& $ScenePython smoke_test.py`。最后一行是 `SMOKE_TEST_OK` 才算通过。

4. 数据：同样先加载 `scene_env.ps1`，再 `& $ScenePython fetch_data.py`。最后一行是 `FETCH_DATA_DONE`。
   - 已整理过要重建，加 `--force`。
   - 想用自己下载的 LLFF 压缩包（比如官方的 `nerf_llff_data.zip`），加 `--llff-zip <路径>`。
   - 之后随时可以 `fetch_data.py --verify` 核对数据没被改过，最后一行是 `VERIFY_DATA_OK`。

5. 3DGS 训练：`powershell -ExecutionPolicy Bypass -File run_flower.ps1 -Step 3dgs`。在 5090 上约 6 分钟，会占满显卡。最后一行是 `RUN_FLOWER_3DGS_DONE`。
   - 输出在数据目录的 `output\3dgs\flower\`，完整日志在 `logs\run_flower-3dgs-flower.log`。
   - 想先试一下，加 `-Iterations 1000 -RunName flower-trial`，不到一分钟，输出放在别的目录。
   - 输出已存在要重跑，加 `-Force`。

6. 参考视角：`run_flower.ps1 -Step ref`。从上一步的 `output\3dgs\flower\` 生成 `data\refs\flower\`，几十秒。最后一行是 `RUN_FLOWER_REF_DONE`。
   - 参考视角是螺旋路径 120 帧里的第 112 帧（Ref-NPR 的配置）。脚本把 120 帧都渲染一遍，和参考图比边缘；第 112 帧或紧挨着它的一帧最像才算通过。
   - 对齐检查图拷到 `review\ref_view\`：`align_overlay.png` 是两张图各半叠加，`align_edges.png` 里参考图的边缘是红、渲染图的是绿，重合处是黄。风格化前先看一眼构图对不对得上。

7. ReGS 风格化：`run_flower.ps1 -Step regs`。参数照作者的 `demo.sh`，3000 次迭代，输出在 `output\regs\flower_blue\`。最后一行是 `RUN_FLOWER_REGS_DONE`。
   - 第一次运行会下载 VGG16 的预训练权重到 `cache\torch\`，要能连上 PyTorch 的下载地址。
   - 试跑加 `-Iterations 300 -RunName flower_blue-trial`。

8. 渲染：`run_flower.ps1 -Step render`（试跑的结果加同样的 `-Iterations`、`-RunName`）。最后一行是 `RUN_FLOWER_RENDER_DONE`。
   - 渲染图在 `output\regs\flower_blue\` 的 `video\`（螺旋路径 120 帧，能写出来时还有 `final_video.mp4`）、`train\`、`test\` 下。
   - 复核用的几张图拷到 `review\flower_blue\`：参考图 `reference.png`，参考视角风格化前后 `ref_view_before.png`、`ref_view_after.png`，螺旋路径上的几帧 `spiral_*.png`（第 0、15、30、45、90 帧），能写出来时还有视频。

Python 脚本从 `scene_env.ps1` 设的环境变量 `SCENE_DATA_ROOT` 取数据目录，所以要在加载过它的 PowerShell 里运行；也可以用 `--data-root` 直接给。

每一步除了看退出码，还要看最后那一行：ReGS 带的光栅器原来有调试用的 `exit()`，会让进程以退出码 0 提前结束。

## 工作副本

`prepare_work.ps1` 在数据目录的 `work\` 下各建一份工作副本，按这个顺序：

1. 关掉换行转换克隆，检出 `scene_env.ps1` 里钉住的提交，`origin` 改回上游地址。

2. 用 `git am` 按文件名顺序打上 `patches/<仓库>/` 下的补丁。

3. ReGS 再加一个本地提交，删掉作者提交的 Linux 构建产物（`submodules/simple-knn/build/`、`simple_knn.egg-info/`）。删除二进制文件的补丁要带上整个文件，超过仓库单文件 1 MiB 的上限，所以由脚本删。

4. 把两份工作副本的源码树哈希写进 `logs\source-trees.txt`。两次准备结果相同，哈希就相同。

5. 在 VS 的 x64 编译环境里，把 ReGS 带的 `diff-gaussian-rasterization`、`simple-knn` 编译装进环境。原版 3DGS 共用这两个扩展：CUDA 源码与它钉住的版本一致，它自己的嵌套子仓库不初始化。

## 补丁

| 补丁 | 改了什么 | 为什么 |
|---|---|---|
| `regs/0001` | 删掉光栅器 Python 包里的调试 `print` 和两处 `exit()`，文件恢复成上游 `59f5f77` 的内容 | 否则训练在第一次光栅化时就以退出码 0 结束 |
| `regs/0002` | `train_ref.py` 三处 `torch.load` 加 `weights_only=False` | PyTorch 2.6 起默认只读张量，读不了检查点元组和 `Camera` 对象 |
| `gaussian-splatting/0001` | 读 COLMAP 时把 SIMPLE_RADIAL 相机当作针孔 | 和 ReGS 的读法一致，两边才读出同一组相机 |

补丁在别处的临时克隆里改好、提交，用 `git format-patch --zero-commit --no-signature` 导出到这里。不改算法和默认超参数。

## 数据

`fetch_data.py` 把数据放在数据目录的 `data\` 下：

- `flower_llff\`：LLFF 的 flower 场景，34 张原图（`images\`）、COLMAP 结果（`sparse\0\`，另加预先生成的 `points3D.ply`）、`poses_bounds.npy`、许可文件。来源是 nerfbaselines 在 Hugging Face 上按场景打的包，地址、提交号和哈希写在脚本里；NeRF 官方 Google Drive 上的压缩包匿名下载要登录。

- `ref_case\flower_blue\`：Ref-NPR 给 flower 做的蓝色风格参考图 `style_blue_flower.png`（实际是 1008×756 的 JPEG）和 `data_config.json`（参考视角是螺旋路径上的第 112 帧）。

- `refs\flower\`：`run_flower.ps1 -Step ref` 生成，不在数据清单里。`ref_view.pth`（参考相机）、`ref_view.png`（这个视角的 3DGS 渲染图）、`flower_blue.png`（参考图原样拷贝），以及对齐检查的两张图和 `align_scores.json`。

- `manifest.json`：数据清单，记来源、许可、两边读取检查的结果和每个文件的哈希。

下载的压缩包留在 `cache\downloads\`，重跑不用再下。

## 日志

- `logs\scene-steps.log`：每步一行，依次是时间、脚本、步骤、`ok` 或 `FAIL`、用时、说明，用 Tab 分隔。

- `logs\source-trees.txt`：最近一次准备的源码树哈希。

- `logs\run_flower-<步骤>-<运行名>.log`：`run_flower.ps1` 各步训练、渲染的完整输出（参考视角一步只有一份，叫 `run_flower-ref.log`）；同名的 `-gpu.csv` 是运行期间每秒的整卡显存。

- 其他命令的完整输出打在控制台；要留存时自己重定向到文件。

## 许可

- LLFF 数据：CC BY 3.0 Unported，许可文件随数据在 `flower_llff\license_CC_BY.txt`。

- Ref-NPR 的参考图：随 Ref-NPR（dvlab-research/Ref-NPR）发布，仓库许可是 Apache-2.0，参考图没有单独的许可说明。

- 原版 3DGS（graphdeco-inria/gaussian-splatting）、ReGS（HarukiYqM/Reference-based-Scene-Stylization）和它们带的光栅器、`simple-knn` 都用 Inria 的 Gaussian-Splatting License，只允许非商业的研究和评估用途。`patches/` 是对它们的修改，受同样的约束。
