"""scene 模块的冒烟测试：regs 环境、两个 CUDA 扩展和两份工作副本能不能用

用法：先在 PowerShell 里加载 scene_env.ps1，再 python smoke_test.py [--only env|ext|imports] [--work-dir <工作副本目录>]
--work-dir 默认是环境变量 SCENE_DATA_ROOT 下的 work。全部检查通过时最后一行打印 SMOKE_TEST_OK；任何一项失败都以非零退出码结束。
光栅器里曾有调试用的 exit()，会让进程以退出码 0 提前结束，所以调用方要同时看哨兵行。
"""

import argparse
import math
import os
import subprocess
import sys
import time
import traceback

SENTINEL = 'SMOKE_TEST_OK'


def check_env():
    import torch

    if not torch.cuda.is_available():
        raise RuntimeError('torch.cuda.is_available() 为假')
    arch_list = torch.cuda.get_arch_list()
    capability = torch.cuda.get_device_capability(0)
    print(f'torch {torch.__version__}，CUDA {torch.version.cuda}，{torch.cuda.get_device_name(0)}，'
          f'算力 {capability[0]}.{capability[1]}，架构列表 {arch_list}')
    if 'sm_120' not in arch_list:
        raise RuntimeError('PyTorch 的架构列表里没有 sm_120')
    # 记下代理变量在不在，用来判断 SSH 或 WMI 启动的进程能不能走平时的网络设置
    for name in ('HTTPS_PROXY', 'HTTP_PROXY'):
        print(f'{name}：{"有" if os.environ.get(name) else "没有"}')


def projection_matrix(znear, zfar, fov_x, fov_y):
    """与 3DGS 的 getProjectionMatrix 相同的透视矩阵（未转置）"""
    import torch

    top = math.tan(fov_y / 2) * znear
    right = math.tan(fov_x / 2) * znear
    matrix = torch.zeros(4, 4)
    matrix[0, 0] = 2.0 * znear / (2 * right)
    matrix[1, 1] = 2.0 * znear / (2 * top)
    matrix[3, 2] = 1.0
    matrix[2, 2] = zfar / (zfar - znear)
    matrix[2, 3] = -(zfar * znear) / (zfar - znear)
    return matrix


def check_knn():
    import torch
    from simple_knn._C import distCUDA2

    torch.manual_seed(0)
    points = torch.rand(4096, 3, device='cuda')
    distances = distCUDA2(points)
    torch.cuda.synchronize()
    if tuple(distances.shape) != (4096,):
        raise RuntimeError(f'distCUDA2 输出形状 {tuple(distances.shape)}，应为 (4096,)')
    if not torch.isfinite(distances).all() or not (distances > 0).all():
        raise RuntimeError('distCUDA2 输出里有非有限值或非正数')
    print(f'distCUDA2：均值 {distances.mean().item():.6f}')


def check_rasterizer():
    import torch
    from diff_gaussian_rasterization import GaussianRasterizationSettings, GaussianRasterizer

    size = 256
    fov = math.radians(60.0)
    count = 2000
    device = 'cuda'
    torch.manual_seed(0)

    # 相机在原点看 +z；高斯点放在正前方 z 约为 4 的一块区域里
    view = torch.eye(4, device=device)
    projection = projection_matrix(0.01, 100.0, fov, fov).transpose(0, 1).to(device)
    full_projection = view.unsqueeze(0).bmm(projection.unsqueeze(0)).squeeze(0)
    settings = GaussianRasterizationSettings(
        image_height=size, image_width=size,
        tanfovx=math.tan(fov / 2), tanfovy=math.tan(fov / 2),
        bg=torch.zeros(3, device=device), scale_modifier=1.0,
        viewmatrix=view, projmatrix=full_projection,
        sh_degree=0, campos=torch.zeros(3, device=device),
        prefiltered=False, debug=False)

    offset = torch.tensor([0.0, 0.0, 4.0], device=device)
    extent = torch.tensor([2.0, 2.0, 1.0], device=device)
    means = ((torch.rand(count, 3, device=device) - 0.5) * extent + offset).requires_grad_(True)
    means_2d = torch.zeros_like(means, requires_grad=True)
    shs = torch.rand(count, 1, 3, device=device).requires_grad_(True)
    opacities = torch.full((count, 1), 0.8, device=device).requires_grad_(True)
    scales = torch.full((count, 3), 0.05, device=device).requires_grad_(True)
    rotations = torch.zeros(count, 4, device=device)
    rotations[:, 0] = 1.0
    rotations.requires_grad_(True)

    rasterizer = GaussianRasterizer(raster_settings=settings)
    color, radii = rasterizer(means3D=means, means2D=means_2d, opacities=opacities, shs=shs,
                              scales=scales, rotations=rotations)
    torch.cuda.synchronize()
    if tuple(color.shape) != (3, size, size):
        raise RuntimeError(f'前向输出形状 {tuple(color.shape)}，应为 (3, {size}, {size})')
    covered = (color.abs().sum(0) > 1e-3).float().mean().item()
    visible = (radii > 0).sum().item()
    print(f'前向：非背景像素 {covered:.1%}，可见高斯 {visible}/{count}')
    if covered < 0.05:
        raise RuntimeError('前向输出几乎全是背景色')

    color.mean().backward()
    torch.cuda.synchronize()
    for name, tensor in (('均值', means), ('屏幕坐标', means_2d), ('SH', shs), ('不透明度', opacities)):
        grad = tensor.grad
        if grad is None or not torch.isfinite(grad).all() or grad.abs().sum().item() == 0:
            raise RuntimeError(f'反向：{name}的梯度缺失、非有限或全为零')
    print('反向：均值、屏幕坐标、SH、不透明度的梯度都正常')


def check_imports(work_dir):
    # 在工作副本目录里导入训练和渲染脚本，确认依赖齐全；子进程隔开，互不影响
    if not work_dir:
        raise RuntimeError('没有工作副本目录：先加载 scene_env.ps1（设 SCENE_DATA_ROOT），或给 --work-dir')
    targets = (('ReGS', 'import train_ref, render'), ('gaussian-splatting', 'import train, render'))
    for name, code in targets:
        repo = os.path.join(work_dir, name)
        if not os.path.isdir(repo):
            raise RuntimeError(f'找不到工作副本：{repo}')
        result = subprocess.run([sys.executable, '-c', code], cwd=repo, capture_output=True, text=True)
        if result.returncode != 0:
            raise RuntimeError(f'{name} 里 `{code}` 失败：\n{result.stderr.strip()}')
        print(f'{name}：{code} 成功')


def main():
    parser = argparse.ArgumentParser(description='scene 模块的冒烟测试')
    parser.add_argument('--only', choices=('env', 'ext', 'imports'), help='只跑一组检查')
    data_root = os.environ.get('SCENE_DATA_ROOT')
    default_work_dir = os.path.join(data_root, 'work') if data_root else None
    parser.add_argument('--work-dir', default=default_work_dir, help='两份工作副本所在的目录')
    args = parser.parse_args()

    groups = {
        'env': [('环境', check_env)],
        'ext': [('simple_knn', check_knn), ('光栅器', check_rasterizer)],
        'imports': [('导入', lambda: check_imports(args.work_dir))],
    }
    names = [args.only] if args.only else ['env', 'ext', 'imports']
    for group in names:
        for label, check in groups[group]:
            start = time.perf_counter()
            try:
                check()
            except Exception:
                traceback.print_exc()
                print(f'CHECK {label} 失败')
                return 1
            print(f'CHECK {label} ok {time.perf_counter() - start:.1f}s')
    print(SENTINEL)
    return 0


if __name__ == '__main__':
    sys.exit(main())
