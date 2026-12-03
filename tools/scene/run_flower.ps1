# 跑 flower 复现流程的一步；每步按退出码、预期产物和日志里的结束标记判断成败
# 用法：powershell -ExecutionPolicy Bypass -File run_flower.ps1 -Step 3dgs [-Iterations 30000] [-RunName flower] [-Force]
# 3dgs：原版 3DGS 从照片训练，存检查点；-Iterations 不是 30000 时是试跑，另给测试和保存的迭代次数
# -RunName：输出放在 output\3dgs\<RunName>，试跑用别的名字，不占正式目录；-Force：输出已存在时删掉重跑
param(
    [Parameter(Mandatory)][ValidateSet('3dgs')][string]$Step,
    [int]$Iterations = 30000,
    [string]$RunName = 'flower',
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\scene_env.ps1"
$ScriptName = 'run_flower'
Initialize-SceneDirs

$FlowerData = Join-Path $SceneDataRoot 'data\flower_llff'
$OutputRoot = Join-Path $SceneDataRoot 'output'
$FormalIterations = 30000
# 正式训练的测试 PSNR 低于它就判失败；推断的正常值是 27～28 dB
$MinTestPsnr = 24

# 训练脚本的输出被管道接走时，Python 会攒着不打、tqdm 会刷得太勤；这两项只影响输出
$env:PYTHONUNBUFFERED = '1'
$env:TQDM_MININTERVAL = '30'

function New-StepOutput {
    param([Parameter(Mandatory)][string]$Path)
    # 只删 output\ 下的目录，防止路径算错时删到别处
    $full = [IO.Path]::GetFullPath($Path)
    $root = [IO.Path]::GetFullPath($OutputRoot).TrimEnd('\') + '\'
    if (-not $full.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) {
        throw "拒绝使用输出目录以外的路径：$full"
    }
    if (Test-Path -LiteralPath $full) {
        if (-not $Force) {
            throw "输出已存在：$full；要重跑请加 -Force"
        }
        Remove-Item -LiteralPath $full -Recurse -Force
    }
    New-Item -ItemType Directory -Path $full | Out-Null
    return $full
}

function Get-GpuMemoryUsed {
    return [int](Get-NativeOutput -FilePath 'nvidia-smi.exe' -ArgumentList @('--query-gpu=memory.used', '--format=csv,noheader,nounits') | Select-Object -First 1)
}

function Invoke-WithGpuSampling {
    # 训练期间另起一个 nvidia-smi 每秒记一次整卡显存，结束后取最大值；整卡的数包括桌面和别的程序
    param(
        [Parameter(Mandatory)][string]$SampleFile,
        [Parameter(Mandatory)][scriptblock]$Action
    )
    $before = Get-GpuMemoryUsed
    $sampler = Start-Process -FilePath 'nvidia-smi.exe' -PassThru -WindowStyle Hidden -ArgumentList @(
        '--query-gpu=memory.used', '--format=csv,noheader,nounits', '-lms', '1000', '-f', "`"$SampleFile`"")
    try {
        & $Action
    }
    finally {
        Stop-Process -Id $sampler.Id -ErrorAction SilentlyContinue
    }
    $peak = Get-Content -LiteralPath $SampleFile | Where-Object { $_ -match '^\s*\d+\s*$' } | ForEach-Object { [int]$_ } | Measure-Object -Maximum
    return ('整卡显存峰值 {0} MB，训练前 {1} MB' -f $peak.Maximum, $before)
}

function Invoke-Train3dgs {
    $model = New-StepOutput -Path (Join-Path $OutputRoot "3dgs\$RunName")
    $log = Join-Path $SceneLogsDir "run_flower-3dgs-$RunName.log"
    $samples = Join-Path $SceneLogsDir "run_flower-3dgs-$RunName-gpu.csv"
    $gsDir = Join-Path $SceneWorkDir 'gaussian-splatting'
    $regsDir = Join-Path $SceneWorkDir 'ReGS'

    $arguments = @('train.py', '-s', $FlowerData, '-m', $model, '--eval', '-r', '4',
        '--iterations', "$Iterations", '--checkpoint_iterations', "$Iterations")
    if ($Iterations -ne $FormalIterations) {
        # 默认只在 7000、30000 次测试和保存，试跑要显式给，才看得到 PSNR
        $arguments += @('--test_iterations', "$Iterations", '--save_iterations', "$Iterations")
    }

    Invoke-SceneStep -Script $ScriptName -Step "train-3dgs-$RunName" -Action {
        Push-Location $gsDir
        try {
            $gpu = Invoke-WithGpuSampling -SampleFile $samples -Action {
                Invoke-Native -FilePath $ScenePython -ArgumentList $arguments -LogPath $log
            }
        }
        finally {
            Pop-Location
        }
        "$Iterations 次迭代，$gpu"
    }

    Invoke-SceneStep -Script $ScriptName -Step "check-3dgs-$RunName" -Action {
        $expected = @(
            (Join-Path $model "chkpnt$Iterations.pth"),
            (Join-Path $model "point_cloud\iteration_$Iterations\point_cloud.ply"))
        foreach ($path in $expected) {
            if (-not (Test-Path -LiteralPath $path)) {
                throw "缺少预期的产物：$path"
            }
        }
        $logArgs = @((Join-Path $PSScriptRoot 'check_flower.py'), 'train-log', '--log', $log, '--iterations', "$Iterations")
        if ($Iterations -eq $FormalIterations) {
            $logArgs += @('--min-psnr', "$MinTestPsnr")
        }
        Invoke-Native -FilePath $ScenePython -ArgumentList $logArgs
        Invoke-Native -FilePath $ScenePython -ArgumentList @(
            (Join-Path $PSScriptRoot 'check_flower.py'), 'checkpoint', '--regs-dir', $regsDir, '--path', $expected[0])
        # 训练不应改动数据目录，按阶段 2 的数据清单再核对一次
        Invoke-Native -FilePath $ScenePython -ArgumentList @((Join-Path $PSScriptRoot 'fetch_data.py'), '--verify')
        $model
    }
}

switch ($Step) {
    '3dgs' { Invoke-Train3dgs }
}

'RUN_FLOWER_{0}_DONE' -f $Step.ToUpper()
