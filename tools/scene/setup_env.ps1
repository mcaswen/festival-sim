# 建 ReGS 与原版 3DGS 共用的 conda 环境 regs，装 requirements-regs.txt 里的包，核对 PyTorch 能用 GPU
# 用法：powershell -ExecutionPolicy Bypass -File setup_env.ps1 [-ExportLock <路径>]
# -ExportLock：装好后把环境里的完整版本导出成锁定清单（本地编译的两个扩展不写进去）
param(
    [string]$ExportLock
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\scene_env.ps1"
$ScriptName = 'setup_env'
Initialize-SceneDirs

Invoke-SceneStep -Script $ScriptName -Step 'check-tools' -Action {
    $missing = @()
    if (-not (Test-Path -LiteralPath $SceneCondaExe)) { $missing += "conda（$SceneCondaExe）" }
    if (-not (Test-Path -LiteralPath (Join-Path $SceneCudaPath 'bin\nvcc.exe'))) { $missing += "CUDA 12.8（$SceneCudaPath）" }
    if (-not (Test-Path -LiteralPath $SceneVcVars)) { $missing += "VS 2022 编译环境（$SceneVcVars）" }
    if (-not (Get-Command nvidia-smi.exe -ErrorAction SilentlyContinue)) { $missing += 'NVIDIA 驱动（nvidia-smi）' }
    if ($missing.Count -gt 0) {
        throw ('缺少：' + ($missing -join '；'))
    }
    'conda、CUDA 12.8、VS、驱动都在'
}

if (-not (Test-Path -LiteralPath $ScenePython)) {
    # 只用 conda-forge 装 Python 本身，不依赖 defaults 频道的服务条款确认；其余的包都用 pip 装
    Invoke-SceneStep -Script $ScriptName -Step 'conda-create' -Action {
        Invoke-Native -FilePath $SceneCondaExe -ArgumentList @(
            'create', '--yes', '--prefix', $SceneEnvPrefix,
            '--override-channels', '--channel', 'conda-forge',
            "python=$ScenePythonVersion", 'pip')
        $SceneEnvPrefix
    }
}

Invoke-SceneStep -Script $ScriptName -Step 'pip-install' -Action {
    Invoke-Native -FilePath $ScenePython -ArgumentList @(
        '-m', 'pip', 'install', '--disable-pip-version-check',
        '--requirement', (Join-Path $PSScriptRoot 'requirements-regs.txt'))
}

Invoke-SceneStep -Script $ScriptName -Step 'check-torch' -Action {
    Invoke-Native -FilePath $ScenePython -ArgumentList @((Join-Path $PSScriptRoot 'smoke_test.py'), '--only', 'env')
}

if ($ExportLock) {
    Invoke-SceneStep -Script $ScriptName -Step 'export-lock' -Action {
        # pip list 的 freeze 格式对 conda 装的包也写版本号（pip freeze 会写成 conda 构建机上的路径），并且列出 setuptools
        $frozen = Get-NativeOutput -FilePath $ScenePython -ArgumentList @('-m', 'pip', 'list', '--format=freeze', '--disable-pip-version-check')
        $packages = $frozen | Where-Object { $_ -notmatch '^(pip|diff[-_]gaussian[-_]rasterization|simple[-_]knn)==' } | Sort-Object
        $header = @(
            ('# 由 setup_env.ps1 -ExportLock 从 regs 环境导出（{0}，Python {1}）' -f (Get-Date -Format 'yyyy-MM-dd'), (Get-NativeOutput -FilePath $ScenePython -ArgumentList @('-c', 'import platform; print(platform.python_version())'))),
            '# 本地编译的 diff_gaussian_rasterization、simple_knn 不在这里，由 prepare_work.ps1 编译安装',
            '--extra-index-url https://download.pytorch.org/whl/cu128'
        )
        $text = (($header + $packages) -join "`n") + "`n"
        [IO.File]::WriteAllText($ExportLock, $text, (New-Object Text.UTF8Encoding $false))
        $ExportLock
    }
}

'SETUP_ENV_DONE'
