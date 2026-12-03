# 跑 flower 复现流程的一步；每步按退出码、预期产物和日志里的结束标记判断成败
# 用法：powershell -ExecutionPolicy Bypass -File run_flower.ps1 -Step <3dgs|ref|regs|render> [-Iterations N] [-RunName 名字] [-Force]
# 3dgs：原版 3DGS 从照片训练，存检查点（默认 30000 次迭代，输出 output\3dgs\flower）
# ref：从 3DGS 的正式结果生成参考视角和对齐检查图（data\refs\flower）
# regs：ReGS 照参考图风格化（默认 3000 次迭代，输出 output\regs\flower_blue）
# render：渲染风格化的结果，检查后把几张图拷到 review\<RunName>
# -Iterations 不是默认值时算试跑；-RunName 让试跑的输出放在别的目录；-Force：输出已存在时删掉重跑
param(
    [Parameter(Mandatory)][ValidateSet('3dgs', 'ref', 'regs', 'render')][string]$Step,
    [int]$Iterations = 0,
    [string]$RunName = '',
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\scene_env.ps1"
$ScriptName = 'run_flower'
Initialize-SceneDirs

$DataDir = Join-Path $SceneDataRoot 'data'
$FlowerData = Join-Path $DataDir 'flower_llff'
$StyleImage = Join-Path $DataDir 'ref_case\flower_blue\style_blue_flower.png'
$RefRoot = Join-Path $DataDir 'refs'
$RefDir = Join-Path $RefRoot 'flower'
$RefImage = Join-Path $RefDir 'flower_blue.png'
$OutputRoot = Join-Path $SceneDataRoot 'output'
$ReviewRoot = Join-Path $SceneDataRoot 'review'
$GsDir = Join-Path $SceneWorkDir 'gaussian-splatting'
$RegsDir = Join-Path $SceneWorkDir 'ReGS'
# 参考视角和风格化都从阶段 3 的正式结果开始
$BaseCheckpoint = Join-Path $OutputRoot '3dgs\flower\chkpnt30000.pth'

# 各步的正式迭代次数和默认运行名；ref 只有一份，不分运行名
$StepDefaults = @{
    '3dgs' = @{ Iterations = 30000; RunName = 'flower' }
    'ref' = @{ Iterations = 0; RunName = '' }
    'regs' = @{ Iterations = 3000; RunName = 'flower_blue' }
    'render' = @{ Iterations = 3000; RunName = 'flower_blue' }
}
$FormalIterations = $StepDefaults[$Step].Iterations
if ($Iterations -le 0) { $Iterations = $FormalIterations }
if (-not $RunName) { $RunName = $StepDefaults[$Step].RunName }
# 3DGS 正式训练的测试 PSNR 低于它就判失败；推断的正常值是 27～28 dB
$MinTestPsnr = 24
# 拷到复核目录的螺旋路径帧；螺旋路径 120 帧转两圈，第 i 帧和第 i+60 帧只在前后方向上不同，第 0、60 帧完全重合
$ReviewFrames = @(0, 15, 30, 45, 90)

# 训练脚本的输出被管道接走时，Python 会攒着不打、tqdm 会刷得太勤；这两项只影响输出
$env:PYTHONUNBUFFERED = '1'
$env:TQDM_MININTERVAL = '30'

function New-StepOutput {
    # 建一步的输出目录；只删 Root 下的目录，防止路径算错时删到别处
    # 已存在时要 -Force 才删；-Replace 用于复核目录这类拷贝出来的目录，总是重建
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Root,
        [switch]$Replace
    )
    $full = [IO.Path]::GetFullPath($Path)
    $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\') + '\'
    if (-not $full.StartsWith($rootFull, [StringComparison]::OrdinalIgnoreCase)) {
        throw "拒绝使用 $rootFull 以外的路径：$full"
    }
    if (Test-Path -LiteralPath $full) {
        if (-not ($Force -or $Replace)) {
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
    # 运行期间在后台作业里每秒查一次整卡显存，追加到文件，结束后取最大值；整卡的数包括桌面和别的程序
    # 不用 nvidia-smi 自己的 -lms -f 循环：它把输出攒在缓冲里，被结束时一行也没写进文件
    param(
        [Parameter(Mandatory)][string]$SampleFile,
        [Parameter(Mandatory)][scriptblock]$Action
    )
    $before = Get-GpuMemoryUsed
    Set-Content -LiteralPath $SampleFile -Value @() -Encoding Ascii
    $smi = (Get-Command nvidia-smi.exe).Source
    $sampler = Start-Job -ArgumentList $smi, $SampleFile -ScriptBlock {
        param($Smi, $File)
        while ($true) {
            $value = & $Smi --query-gpu=memory.used --format=csv,noheader,nounits | Select-Object -First 1
            Add-Content -LiteralPath $File -Value $value -Encoding Ascii
            Start-Sleep -Seconds 1
        }
    }
    try {
        & $Action
    }
    finally {
        Stop-Job -Job $sampler
        Remove-Job -Job $sampler -Force
    }
    $samples = @(Get-Content -LiteralPath $SampleFile | Where-Object { $_ -match '^\s*\d+\s*$' } | ForEach-Object { [int]$_ })
    $peak = $samples | Measure-Object -Maximum
    return ('整卡显存峰值 {0} MB，训练前 {1} MB，{2} 个采样' -f $peak.Maximum, $before, $samples.Count)
}

function Invoke-Python {
    # 在某份工作副本目录里运行 Python，输出另存日志时给 LogPath
    param(
        [Parameter(Mandatory)][string]$WorkDir,
        [Parameter(Mandatory)][string[]]$ArgumentList,
        [string]$LogPath
    )
    Push-Location $WorkDir
    try {
        Invoke-Native -FilePath $ScenePython -ArgumentList $ArgumentList -LogPath $LogPath
    }
    finally {
        Pop-Location
    }
}

function Invoke-CheckFlower {
    param([Parameter(Mandatory)][string[]]$ArgumentList)
    Invoke-Native -FilePath $ScenePython -ArgumentList (@((Join-Path $PSScriptRoot 'check_flower.py')) + $ArgumentList)
}

function Test-DataUnchanged {
    # 训练和渲染都不应改动数据，按阶段 2 的数据清单再核对一次
    Invoke-Native -FilePath $ScenePython -ArgumentList @((Join-Path $PSScriptRoot 'fetch_data.py'), '--verify')
}

function Assert-Exists {
    param([Parameter(Mandatory)][string[]]$Paths, [string]$Hint = '')
    foreach ($path in $Paths) {
        if (-not (Test-Path -LiteralPath $path)) {
            throw "缺少：$path$Hint"
        }
    }
}

function Invoke-Train3dgs {
    $model = New-StepOutput -Path (Join-Path $OutputRoot "3dgs\$RunName") -Root $OutputRoot
    $log = Join-Path $SceneLogsDir "run_flower-3dgs-$RunName.log"
    $samples = Join-Path $SceneLogsDir "run_flower-3dgs-$RunName-gpu.csv"

    $arguments = @('train.py', '-s', $FlowerData, '-m', $model, '--eval', '-r', '4',
        '--iterations', "$Iterations", '--checkpoint_iterations', "$Iterations")
    if ($Iterations -ne $FormalIterations) {
        # 默认只在 7000、30000 次测试和保存，试跑要显式给，才看得到 PSNR
        $arguments += @('--test_iterations', "$Iterations", '--save_iterations', "$Iterations")
    }

    Invoke-SceneStep -Script $ScriptName -Step "train-3dgs-$RunName" -Action {
        $gpu = Invoke-WithGpuSampling -SampleFile $samples -Action {
            Invoke-Python -WorkDir $GsDir -ArgumentList $arguments -LogPath $log
        }
        "$Iterations 次迭代，$gpu"
    }

    Invoke-SceneStep -Script $ScriptName -Step "check-3dgs-$RunName" -Action {
        $checkpoint = Join-Path $model "chkpnt$Iterations.pth"
        Assert-Exists -Paths @($checkpoint, (Join-Path $model "point_cloud\iteration_$Iterations\point_cloud.ply"))
        $logArgs = @('train-log', '--log', $log, '--iterations', "$Iterations")
        if ($Iterations -eq $FormalIterations) {
            $logArgs += @('--min-psnr', "$MinTestPsnr")
        }
        Invoke-CheckFlower -ArgumentList $logArgs
        Invoke-CheckFlower -ArgumentList @('checkpoint', '--regs-dir', $RegsDir, '--path', $checkpoint)
        Test-DataUnchanged
        $model
    }
}

function Invoke-RefView {
    $log = Join-Path $SceneLogsDir 'run_flower-ref.log'
    Invoke-SceneStep -Script $ScriptName -Step 'make-ref-view' -Action {
        Assert-Exists -Paths @($BaseCheckpoint) -Hint '；先跑 -Step 3dgs'
        $dir = New-StepOutput -Path $RefDir -Root $RefRoot
        Invoke-Python -WorkDir $RegsDir -LogPath $log -ArgumentList @(
            (Join-Path $PSScriptRoot 'make_ref_view.py'), '--regs-dir', $RegsDir, '--source', $FlowerData,
            '--checkpoint', $BaseCheckpoint, '--style', $StyleImage, '--ref-dir', $dir)
        $dir
    }

    Invoke-SceneStep -Script $ScriptName -Step 'check-ref-view' -Action {
        Assert-Exists -Paths @((Join-Path $RefDir 'ref_view.pth'), (Join-Path $RefDir 'ref_view.png'), $RefImage)
        Invoke-CheckFlower -ArgumentList @('ref-view', '--regs-dir', $RegsDir, '--ref-dir', $RefDir)
        $review = New-StepOutput -Path (Join-Path $ReviewRoot 'ref_view') -Root $ReviewRoot -Replace
        foreach ($name in @('align_overlay.png', 'align_edges.png', 'ref_view.png', 'flower_blue.png')) {
            Copy-Item -LiteralPath (Join-Path $RefDir $name) -Destination $review
        }
        Test-DataUnchanged
        $review
    }
}

function Invoke-Stylize {
    Assert-Exists -Paths @($BaseCheckpoint, (Join-Path $RefDir 'ref_view.pth'), $RefImage) -Hint '；先跑 -Step 3dgs 和 -Step ref'
    $model = New-StepOutput -Path (Join-Path $OutputRoot "regs\$RunName") -Root $OutputRoot
    $log = Join-Path $SceneLogsDir "run_flower-regs-$RunName.log"
    $samples = Join-Path $SceneLogsDir "run_flower-regs-$RunName-gpu.csv"

    # 参数照作者的 demo.sh；--densify_grad_threshold 用 demo.sh 的 5e-5（README 写的是 3e-5）
    $arguments = @('train_ref.py', '--eval', '-s', $FlowerData, '-m', $model, '--convert_SHs_python', '--sh_degree', '3',
        '--start_checkpoint', $BaseCheckpoint, '--iterations', "$Iterations", '--densify_until_iter', '1500',
        '--ref_img', $RefImage, '--scene_id', '-1', '--densify_grad_threshold', '5e-5')

    Invoke-SceneStep -Script $ScriptName -Step "train-regs-$RunName" -Action {
        $gpu = Invoke-WithGpuSampling -SampleFile $samples -Action {
            Invoke-Python -WorkDir $RegsDir -ArgumentList $arguments -LogPath $log
        }
        "$Iterations 次迭代，$gpu"
    }

    Invoke-SceneStep -Script $ScriptName -Step "check-regs-$RunName" -Action {
        Assert-Exists -Paths @((Join-Path $model "point_cloud\iteration_$Iterations\point_cloud.ply"))
        Invoke-CheckFlower -ArgumentList @('train-log', '--log', $log)
        Test-DataUnchanged
        $model
    }
}

function Invoke-Render {
    $model = Join-Path $OutputRoot "regs\$RunName"
    Assert-Exists -Paths @((Join-Path $model "point_cloud\iteration_$Iterations\point_cloud.ply")) -Hint '；先跑 -Step regs'
    $log = Join-Path $SceneLogsDir "run_flower-render-$RunName.log"
    $samples = Join-Path $SceneLogsDir "run_flower-render-$RunName-gpu.csv"

    Invoke-SceneStep -Script $ScriptName -Step "render-$RunName" -Action {
        $gpu = Invoke-WithGpuSampling -SampleFile $samples -Action {
            Invoke-Python -WorkDir $RegsDir -ArgumentList @('render.py', '-m', $model, '--iteration', "$Iterations") -LogPath $log
        }
        "第 $Iterations 次迭代的结果，$gpu"
    }

    Invoke-SceneStep -Script $ScriptName -Step "check-render-$RunName" -Action {
        Invoke-CheckFlower -ArgumentList @('renders', '--model', $model, '--iteration', "$Iterations", '--ref-dir', $RefDir)
        # 复核图：参考图、参考视角风格化前后、螺旋路径上的几帧、视频（有的话）
        $video = Join-Path $model "video\ours_$Iterations"
        $index = (Get-Content -LiteralPath (Join-Path $RefDir 'align_scores.json') -Raw | ConvertFrom-Json).spiral_index
        $review = New-StepOutput -Path (Join-Path $ReviewRoot $RunName) -Root $ReviewRoot -Replace
        Copy-Item -LiteralPath $RefImage -Destination (Join-Path $review 'reference.png')
        Copy-Item -LiteralPath (Join-Path $RefDir 'ref_view.png') -Destination (Join-Path $review 'ref_view_before.png')
        Copy-Item -LiteralPath (Join-Path $video ('{0:D5}.png' -f $index)) -Destination (Join-Path $review 'ref_view_after.png')
        foreach ($frame in $ReviewFrames) {
            Copy-Item -LiteralPath (Join-Path $video ('{0:D5}.png' -f $frame)) -Destination (Join-Path $review ('spiral_{0:D3}.png' -f $frame))
        }
        $mp4 = Join-Path $video 'final_video.mp4'
        if ((Test-Path -LiteralPath $mp4) -and (Get-Item -LiteralPath $mp4).Length -gt 0) {
            Copy-Item -LiteralPath $mp4 -Destination $review
        }
        Test-DataUnchanged
        $review
    }
}

switch ($Step) {
    '3dgs' { Invoke-Train3dgs }
    'ref' { Invoke-RefView }
    'regs' { Invoke-Stylize }
    'render' { Invoke-Render }
}

'RUN_FLOWER_{0}_DONE' -f $Step.ToUpper()
