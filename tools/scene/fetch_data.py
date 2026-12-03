"""下载并整理 ReGS 复现要用的数据：LLFF 的 flower 场景和 Ref-NPR 的 flower_blue 参考图

用法：先在 PowerShell 里加载 scene_env.ps1，再
    python fetch_data.py [--llff-zip <本地压缩包>] [--force]   下载、整理、检查，写数据清单
    python fetch_data.py --verify                              按数据清单重算哈希
数据目录取环境变量 SCENE_DATA_ROOT 或 --data-root。
成功时最后一行分别打印 FETCH_DATA_DONE、VERIFY_DATA_OK；失败以非零退出码结束。
"""

import argparse
import datetime
import hashlib
import json
import os
import shutil
import subprocess
import sys
import time
import urllib.request
import zipfile

# nerfbaselines 在 Hugging Face 上按场景打的 LLFF 包；NeRF 官方 Drive 上的压缩包匿名下载要登录
LLFF_REVISION = '6a638951a007c8b47eb8a0301d48b04d18e955cf'
LLFF_URL = f'https://huggingface.co/datasets/nerfbaselines/nerfbaselines-data/resolve/{LLFF_REVISION}/llff/flower.zip'
LLFF_SHA256 = 'b7a3ab4f340aea531edd1c5e93ff53c9da2f7d21a987cf3d87279006ee4eac56'
LLFF_LICENSE = 'CC BY 3.0 Unported（LLFF 原始发布，见 flower_llff/license_CC_BY.txt）'
# 只解出训练用得到的部分和许可文件；两边都从原图按 1/4 缩放，不读 images_4、images_8
LLFF_KEEP = ('images/', 'sparse/0/', 'poses_bounds.npy', 'license_CC_BY.txt')

# Ref-NPR 的 Google Drive 文件夹 ref_case/flower_blue 里的两个文件
REF_FILES = {
    'data_config.json': ('1RjV2xbvYv6SIP6zKz0KwUMJ8hYzoYGBH',
                         'e330991fa91754a75d42f6ee238fb956f1b605fa36cc8c3496cd9186a1937043'),
    'style_blue_flower.png': ('1bYz3faAVA7ttV8e6dI2zZX92ejFmItRp',
                              '66f58d20553dd55022dfce9f01439111878289de7b58e64753fa96a7e68f7af2'),
}
REF_URL = 'https://drive.usercontent.google.com/download?id={}&export=download'
REF_LICENSE = 'Ref-NPR 仓库（dvlab-research/Ref-NPR）的 LICENSE 为 Apache-2.0；参考图随它发布，没有单独的许可说明'
REF_TEMPLATE_INDEX = 112

EXPECTED_CAMERAS = 34

# 在工作副本目录里运行的检查代码：读相机模型和全部相机，打印一行以 READER 开头的结果
READER_CODE = '''
import sys
from scene.colmap_loader import read_intrinsics_binary
from scene.dataset_readers import readColmapSceneInfo
path = sys.argv[1]
models = sorted({c.model for c in read_intrinsics_binary(path + "/sparse/0/cameras.bin").values()})
info = readColmapSceneInfo(path, None, True)
first = info.train_cameras[0]
print("READER", len(info.train_cameras), len(info.test_cameras), ",".join(models), first.width, first.height)
'''

PLY_CODE = '''
import sys
from scene.colmap_loader import read_points3D_binary
from scene.dataset_readers import storePly
xyz, rgb, _ = read_points3D_binary(sys.argv[1])
storePly(sys.argv[2], xyz, rgb)
print("PLY", xyz.shape[0])
'''


def sha256_of(path):
    digest = hashlib.sha256()
    with open(path, 'rb') as stream:
        for block in iter(lambda: stream.read(1 << 20), b''):
            digest.update(block)
    return digest.hexdigest()


def download(url, target, expected_sha256=None):
    """下载到 target；先写 .part，哈希对了再改名。已存在且哈希对的跳过"""
    if os.path.exists(target) and (expected_sha256 is None or sha256_of(target) == expected_sha256):
        print(f'已有 {target}，跳过下载')
        return
    partial = target + '.part'
    start = time.perf_counter()
    with urllib.request.urlopen(url, timeout=60) as response, open(partial, 'wb') as stream:
        total = int(response.headers.get('Content-Length') or 0)
        received = 0
        next_report = 0.1
        for block in iter(lambda: response.read(1 << 20), b''):
            stream.write(block)
            received += len(block)
            if total > 10_000_000 and received / total >= next_report:
                print(f'  {received / 1e6:.0f} / {total / 1e6:.0f} MB')
                next_report += 0.1
    actual = sha256_of(partial)
    if expected_sha256 and actual != expected_sha256:
        os.remove(partial)
        raise RuntimeError(f'{url} 的 SHA256 是 {actual}，应为 {expected_sha256}')
    os.replace(partial, target)
    print(f'下载 {os.path.basename(target)}：{received / 1e6:.1f} MB，{time.perf_counter() - start:.1f}s')


def remove_inside(root, path):
    # 只删数据目录里的东西，防止路径算错时删到别处
    full = os.path.abspath(path)
    if os.path.commonpath([os.path.abspath(root), full]) != os.path.abspath(root):
        raise RuntimeError(f'拒绝删除数据目录以外的路径：{full}')
    if os.path.isdir(full):
        shutil.rmtree(full)


def extract_flower(zip_path, target):
    with zipfile.ZipFile(zip_path) as archive:
        names = archive.namelist()
        # 官方 nerf_llff_data.zip 和分场景包的前缀不同，找以 flower/ 结尾的那一层
        prefixes = sorted({name[:name.index('flower/') + len('flower/')] for name in names if 'flower/' in name}, key=len)
        if not prefixes:
            raise RuntimeError(f'{zip_path} 里没有 flower/ 目录')
        prefix = prefixes[0]
        count = 0
        for name in names:
            if not name.startswith(prefix) or name.endswith('/'):
                continue
            relative = name[len(prefix):]
            if not relative.startswith(LLFF_KEEP):
                continue
            if '..' in relative.split('/') or os.path.isabs(relative):
                raise RuntimeError(f'压缩包里有不安全的路径：{name}')
            destination = os.path.join(target, *relative.split('/'))
            os.makedirs(os.path.dirname(destination), exist_ok=True)
            with archive.open(name) as source, open(destination, 'wb') as stream:
                shutil.copyfileobj(source, stream)
            count += 1
    print(f'解出 {count} 个文件到 {target}（压缩包里的前缀 {prefix}）')


def run_in_repo(repo, code, *arguments):
    result = subprocess.run([sys.executable, '-c', code, *arguments], cwd=repo, capture_output=True, text=True)
    if result.returncode != 0:
        raise RuntimeError(f'{repo} 里运行检查失败：\n{result.stderr.strip()}')
    return result.stdout


def check_readers(work_dir, flower_dir):
    results = {}
    for name in ('ReGS', 'gaussian-splatting'):
        output = run_in_repo(os.path.join(work_dir, name), READER_CODE, flower_dir)
        line = next((l for l in output.splitlines() if l.startswith('READER ')), None)
        if line is None:
            raise RuntimeError(f'{name} 的读取检查没有输出结果行')
        _, train, test, models, width, height = line.split()
        results[name] = {'train': int(train), 'test': int(test), 'camera_models': models.split(','),
                         'width': int(width), 'height': int(height)}
        print(f'{name}：训练 {train}、测试 {test}，相机模型 {models}，原图 {width}×{height}')
        if int(train) + int(test) != EXPECTED_CAMERAS:
            raise RuntimeError(f'{name} 读出 {int(train) + int(test)} 个相机，应为 {EXPECTED_CAMERAS}')
    if results['ReGS'] != results['gaussian-splatting']:
        raise RuntimeError('ReGS 和原版 3DGS 读出的相机不一致')
    return results


def list_files(data_dir):
    files = {}
    for sub in ('flower_llff', 'ref_case'):
        for folder, _, names in os.walk(os.path.join(data_dir, sub)):
            for name in names:
                path = os.path.join(folder, name)
                key = os.path.relpath(path, data_dir).replace(os.sep, '/')
                files[key] = path
    return files


def fetch(args, data_root):
    data_dir = os.path.join(data_root, 'data')
    downloads = os.path.join(data_root, 'cache', 'downloads')
    flower_dir = os.path.join(data_dir, 'flower_llff')
    ref_dir = os.path.join(data_dir, 'ref_case', 'flower_blue')
    os.makedirs(downloads, exist_ok=True)

    for existing in (flower_dir, ref_dir):
        if os.path.exists(existing):
            if not args.force:
                raise RuntimeError(f'{existing} 已存在；要重建请加 --force')
            remove_inside(data_dir, existing)

    if args.llff_zip:
        zip_path = os.path.abspath(args.llff_zip)
        llff_source = {'name': 'LLFF flower', 'local_zip': zip_path}
    else:
        zip_path = os.path.join(downloads, 'llff_flower.zip')
        download(LLFF_URL, zip_path, LLFF_SHA256)
        llff_source = {'name': 'LLFF flower', 'url': LLFF_URL, 'revision': LLFF_REVISION}
    llff_source['sha256'] = sha256_of(zip_path)
    llff_source['license'] = LLFF_LICENSE
    extract_flower(zip_path, flower_dir)

    os.makedirs(ref_dir)
    for name, (file_id, expected) in REF_FILES.items():
        download(REF_URL.format(file_id), os.path.join(ref_dir, name), expected)
    with open(os.path.join(ref_dir, 'data_config.json'), encoding='utf-8') as stream:
        config = json.load(stream)
    if config.get('tmpl_idx_test') != REF_TEMPLATE_INDEX:
        raise RuntimeError(f"data_config.json 的 tmpl_idx_test 是 {config.get('tmpl_idx_test')}，应为 {REF_TEMPLATE_INDEX}")

    # 预先生成 points3D.ply，训练时读取代码就不会往数据目录里写
    ply = run_in_repo(os.path.join(args.work_dir, 'gaussian-splatting'), PLY_CODE,
                      os.path.join(flower_dir, 'sparse', '0', 'points3D.bin'),
                      os.path.join(flower_dir, 'sparse', '0', 'points3D.ply'))
    print(ply.strip())

    readers = check_readers(args.work_dir, flower_dir)
    image_count = len(os.listdir(os.path.join(flower_dir, 'images')))
    if image_count != EXPECTED_CAMERAS:
        raise RuntimeError(f'images 里有 {image_count} 张，应为 {EXPECTED_CAMERAS}')

    manifest = {
        'generated': datetime.datetime.now().isoformat(timespec='seconds'),
        'sources': [
            llff_source,
            {'name': 'Ref-NPR flower_blue', 'files': {name: REF_URL.format(file_id) for name, (file_id, _) in REF_FILES.items()},
             'license': REF_LICENSE, 'tmpl_idx_test': config['tmpl_idx_test']},
        ],
        'checks': {'readers': readers},
        'files': {key: {'size': os.path.getsize(path), 'sha256': sha256_of(path)}
                  for key, path in sorted(list_files(data_dir).items())},
    }
    with open(os.path.join(data_dir, 'manifest.json'), 'w', encoding='utf-8', newline='\n') as stream:
        json.dump(manifest, stream, ensure_ascii=False, indent=2)
        stream.write('\n')
    print(f"数据清单：{len(manifest['files'])} 个文件")
    print('FETCH_DATA_DONE')


def verify(data_root):
    data_dir = os.path.join(data_root, 'data')
    with open(os.path.join(data_dir, 'manifest.json'), encoding='utf-8') as stream:
        manifest = json.load(stream)
    actual = list_files(data_dir)
    problems = []
    for key, expected in manifest['files'].items():
        if key not in actual:
            problems.append(f'缺失 {key}')
        elif sha256_of(actual[key]) != expected['sha256']:
            problems.append(f'改动 {key}')
    problems += [f'多出 {key}' for key in sorted(set(actual) - set(manifest['files']))]
    if problems:
        print('\n'.join(problems))
        raise RuntimeError(f'数据与清单不一致：{len(problems)} 处')
    print(f"{len(manifest['files'])} 个文件与清单一致")
    print('VERIFY_DATA_OK')


def main():
    parser = argparse.ArgumentParser(description='下载并整理 LLFF flower 与 Ref-NPR 参考图')
    parser.add_argument('--data-root', default=os.environ.get('SCENE_DATA_ROOT'), help='数据目录（默认取 SCENE_DATA_ROOT）')
    parser.add_argument('--work-dir', help='两份工作副本所在的目录（默认是数据目录下的 work）')
    parser.add_argument('--llff-zip', help='改用本地的 LLFF 压缩包（分场景包或官方 nerf_llff_data.zip）')
    parser.add_argument('--force', action='store_true', help='已整理过时删掉重建')
    parser.add_argument('--verify', action='store_true', help='只按数据清单重算哈希')
    args = parser.parse_args()
    if not args.data_root:
        print('没有数据目录：先加载 scene_env.ps1（设 SCENE_DATA_ROOT），或给 --data-root')
        return 2
    args.work_dir = args.work_dir or os.path.join(args.data_root, 'work')
    try:
        if args.verify:
            verify(args.data_root)
        else:
            fetch(args, args.data_root)
    except Exception as error:
        print(f'失败：{error}')
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
