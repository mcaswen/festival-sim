"""检查 flower 流程每一步的产物，由 run_flower.ps1 在每步之后调用

用法：
    python check_flower.py train-log --log <训练日志> [--iterations N [--min-psnr 24]]
        找结束标记 Training complete. 和各次测试的 PSNR；给了 --iterations 时要有第 N 次的测试结果，
        给了 --min-psnr 时检查它；ReGS 的训练日志没有测试结果，只给 --log
    python check_flower.py checkpoint --regs-dir <ReGS 工作副本> --path <chkpntN.pth>
        按 ReGS 的读法（torch.load 加 restore_for_sty）读入 3DGS 的检查点
    python check_flower.py ref-view --regs-dir <ReGS 工作副本> --ref-dir <参考视角目录>
        按 train_ref.py 的读法读参考视角的三个文件，核对尺寸；按 align_scores.json 判断参考视角对不对得上
    python check_flower.py renders --model <ReGS 输出目录> --iteration N --ref-dir <参考视角目录>
        render.py 的帧数是否齐全；参考视角上风格化前后和参考图的 PSNR，风格化后要更高
通过时最后一行打印 CHECK_FLOWER_OK；失败以非零退出码结束。
"""

import argparse
import json
import math
import os
import re
import sys

# 3DGS 的测试结果行，L1 和 PSNR 是张量的打印格式，例如 PSNR tensor(27.1, device='cuda:0', dtype=torch.float64)
EVAL_LINE = re.compile(r'\[ITER (\d+)\] Evaluating (\w+): L1 (?:tensor\()?([-\d.e]+).*?PSNR (?:tensor\()?([-\d.e]+)')
END_MARKER = 'Training complete.'


def check_train_log(args):
    with open(args.log, encoding='utf-8', errors='replace') as stream:
        text = stream.read()
    if END_MARKER not in text:
        raise RuntimeError(f'日志里没有结束标记 {END_MARKER}')
    results = {}
    for match in EVAL_LINE.finditer(text):
        iteration, split, l1, psnr = int(match.group(1)), match.group(2), float(match.group(3)), float(match.group(4))
        results[(iteration, split)] = (l1, psnr)
        print(f'第 {iteration} 次 {split}：L1 {l1:.4f}，PSNR {psnr:.2f} dB')
    if args.iterations is None:
        if args.min_psnr is not None:
            raise RuntimeError('给了 --min-psnr 就要给 --iterations')
        return
    final = results.get((args.iterations, 'test'))
    if final is None:
        raise RuntimeError(f'日志里没有第 {args.iterations} 次的测试结果')
    if args.min_psnr is not None and final[1] < args.min_psnr:
        raise RuntimeError(f'第 {args.iterations} 次的测试 PSNR {final[1]:.2f} dB 低于 {args.min_psnr} dB')


def check_checkpoint(args):
    # 只导入 ReGS 的包：它和原版 3DGS 的包同名，不能放在同一个进程里
    sys.path.insert(0, args.regs_dir)
    from argparse import ArgumentParser

    import torch
    from arguments import OptimizationParams
    from scene import GaussianModel

    parser = ArgumentParser()
    optimization = OptimizationParams(parser)
    options = optimization.extract(parser.parse_args([]))
    model_params, iteration = torch.load(args.path, weights_only=False)
    gaussians = GaussianModel(3)
    gaussians.restore_for_sty(model_params, options)
    count = gaussians.get_xyz.shape[0]
    print(f'检查点：第 {iteration} 次迭代，{count} 个高斯，ReGS 的 restore_for_sty 读入成功')
    if count == 0:
        raise RuntimeError('检查点里没有高斯')


def check_ref_view(args):
    # 照 train_ref.py 的读法：torch.load 读整个 Camera，PIL 读 ref_view.png，cv2 读参考图
    sys.path.insert(0, args.regs_dir)
    import cv2
    import torch
    from PIL import Image
    from utils.general_utils import PILtoTorch2

    camera = torch.load(os.path.join(args.ref_dir, 'ref_view.pth'), weights_only=False)
    view = PILtoTorch2(Image.open(os.path.join(args.ref_dir, 'ref_view.png')))
    style = cv2.imread(os.path.join(args.ref_dir, args.ref_name))
    if type(camera).__name__ != 'Camera':
        raise RuntimeError(f'ref_view.pth 里是 {type(camera).__name__}，不是 Camera')
    size = (camera.image_height, camera.image_width)
    print(f'参考相机 {size[1]}×{size[0]}，ref_view.png {view.shape[2]}×{view.shape[1]}')
    if tuple(view.shape[1:]) != size or tuple(camera.original_image.shape[1:]) != size:
        raise RuntimeError('参考相机、ref_view.png 的尺寸不一致')
    if style is None:
        raise RuntimeError(f'读不出参考图 {args.ref_name}')
    if style.shape[:2] != size:
        raise RuntimeError(f'参考图是 {style.shape[1]}×{style.shape[0]}，和参考相机不一致')

    with open(os.path.join(args.ref_dir, 'align_scores.json'), encoding='utf-8') as stream:
        align = json.load(stream)
    frames, index, best = align['spiral_frames'], align['spiral_index'], align['best_index']
    scores = align['scores']
    # 螺旋路径首尾相接，帧号的距离按环来算
    offset = min(abs(best - index), frames - abs(best - index))
    print(f'边缘相关：第 {index} 帧 {scores[index]:.3f}，最高的第 {best} 帧 {scores[best]:.3f}，相差 {offset} 帧')
    if offset > args.max_offset:
        raise RuntimeError(f'边缘相关最高的是第 {best} 帧，离参考视角第 {index} 帧超过 {args.max_offset} 帧，参考视角对不上')


def psnr(a, b):
    # 两张 8 位图按 0～1 的取值算，和 ReGS utils/image_utils.py 的 psnr 同一个定义
    diff = (a.astype('float64') - b.astype('float64')) / 255.0
    mse = float((diff * diff).mean())
    return float('inf') if mse == 0 else -10.0 * math.log10(mse)


def check_renders(args):
    import cv2

    video_dir = os.path.join(args.model, 'video', f'ours_{args.iteration}')
    frames = sorted(name for name in os.listdir(video_dir) if name.endswith('.png'))
    print(f'螺旋路径 {len(frames)} 帧')
    if len(frames) != args.frames:
        raise RuntimeError(f'螺旋路径应有 {args.frames} 帧')
    for split, expected in (('train', args.train), ('test', args.test)):
        folder = os.path.join(args.model, split, f'ours_{args.iteration}', 'renders')
        count = len([name for name in os.listdir(folder) if name.endswith('.png')])
        print(f'{split} 视角 {count} 张')
        if count != expected:
            raise RuntimeError(f'{split} 视角应有 {expected} 张')
    video = os.path.join(video_dir, 'final_video.mp4')
    # OpenCV 写视频失败时不报错，帧图才是产物，视频只报告
    if os.path.exists(video) and os.path.getsize(video) > 0:
        print(f'视频 {os.path.getsize(video) / 1e6:.1f} MB')
    else:
        print('没有视频文件（不算失败）')

    with open(os.path.join(args.ref_dir, 'align_scores.json'), encoding='utf-8') as stream:
        index = json.load(stream)['spiral_index']
    style = cv2.imread(os.path.join(args.ref_dir, args.ref_name))
    before = cv2.imread(os.path.join(args.ref_dir, 'ref_view.png'))
    after = cv2.imread(os.path.join(video_dir, f'{index:05d}.png'))
    if style is None or before is None or after is None:
        raise RuntimeError('参考图、ref_view.png 或参考视角的渲染图读不出来')
    if not style.shape == before.shape == after.shape:
        raise RuntimeError('参考图和两张渲染图的尺寸不一致')
    psnr_before, psnr_after = psnr(before, style), psnr(after, style)
    print(f'参考视角（第 {index} 帧）和参考图的 PSNR：风格化前 {psnr_before:.2f} dB，风格化后 {psnr_after:.2f} dB')
    if psnr_after <= psnr_before:
        raise RuntimeError('风格化后在参考视角上没有更接近参考图')


def main():
    parser = argparse.ArgumentParser(description='检查 flower 流程每一步的产物')
    commands = parser.add_subparsers(dest='command', required=True)
    train_log = commands.add_parser('train-log', help='训练日志的结束标记和 PSNR')
    train_log.add_argument('--log', required=True)
    train_log.add_argument('--iterations', type=int)
    train_log.add_argument('--min-psnr', type=float)
    checkpoint = commands.add_parser('checkpoint', help='ReGS 能否读入 3DGS 的检查点')
    checkpoint.add_argument('--regs-dir', required=True)
    checkpoint.add_argument('--path', required=True)
    ref_view = commands.add_parser('ref-view', help='参考视角能否按 train_ref.py 的读法读入、对不对得上')
    ref_view.add_argument('--regs-dir', required=True)
    ref_view.add_argument('--ref-dir', required=True)
    ref_view.add_argument('--ref-name', default='flower_blue.png')
    ref_view.add_argument('--max-offset', type=int, default=1, help='边缘相关最高的帧离参考视角最多几帧')
    renders = commands.add_parser('renders', help='render.py 的渲染图齐不齐，参考视角上是否更接近参考图')
    renders.add_argument('--model', required=True)
    renders.add_argument('--iteration', type=int, required=True)
    renders.add_argument('--ref-dir', required=True)
    renders.add_argument('--ref-name', default='flower_blue.png')
    renders.add_argument('--frames', type=int, default=120)
    renders.add_argument('--train', type=int, default=29)
    renders.add_argument('--test', type=int, default=5)
    args = parser.parse_args()
    commands_by_name = {'train-log': check_train_log, 'checkpoint': check_checkpoint,
                        'ref-view': check_ref_view, 'renders': check_renders}
    try:
        commands_by_name[args.command](args)
    except Exception as error:
        print(f'失败：{error}')
        return 1
    print('CHECK_FLOWER_OK')
    return 0


if __name__ == '__main__':
    sys.exit(main())
