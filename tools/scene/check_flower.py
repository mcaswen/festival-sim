"""检查 flower 流程每一步的产物，由 run_flower.ps1 在每步之后调用

用法：
    python check_flower.py train-log --log <训练日志> --iterations N [--min-psnr 24]
        找结束标记 Training complete. 和各次测试的 PSNR；给了 --min-psnr 时检查第 N 次的测试 PSNR
    python check_flower.py checkpoint --regs-dir <ReGS 工作副本> --path <chkpntN.pth>
        按 ReGS 的读法（torch.load 加 restore_for_sty）读入 3DGS 的检查点
通过时最后一行打印 CHECK_FLOWER_OK；失败以非零退出码结束。
"""

import argparse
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


def main():
    parser = argparse.ArgumentParser(description='检查 flower 流程每一步的产物')
    commands = parser.add_subparsers(dest='command', required=True)
    train_log = commands.add_parser('train-log', help='训练日志的结束标记和 PSNR')
    train_log.add_argument('--log', required=True)
    train_log.add_argument('--iterations', type=int, required=True)
    train_log.add_argument('--min-psnr', type=float)
    checkpoint = commands.add_parser('checkpoint', help='ReGS 能否读入 3DGS 的检查点')
    checkpoint.add_argument('--regs-dir', required=True)
    checkpoint.add_argument('--path', required=True)
    args = parser.parse_args()
    try:
        if args.command == 'train-log':
            check_train_log(args)
        else:
            check_checkpoint(args)
    except Exception as error:
        print(f'失败：{error}')
        return 1
    print('CHECK_FLOWER_OK')
    return 0


if __name__ == '__main__':
    sys.exit(main())
