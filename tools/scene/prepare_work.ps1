# 建 ReGS 与原版 3DGS 的工作副本：克隆、检出钉住的提交、打补丁、删作者提交的构建产物、编译两个 CUDA 扩展
# 用法：powershell -ExecutionPolicy Bypass -File prepare_work.ps1 [-ReGSSource <源>] [-GaussianSplattingSource <源>] [-Force] [-SkipBuild]
# 源可以是 Git bundle，也可以是已初始化的子仓库目录；不给时用本仓库 external/ 下的子仓库
# -Force：工作副本已存在时删掉重建；-SkipBuild：只准备源码，不编译
param(
    [string]$ReGSSource = (Join-Path $PSScriptRoot '..\..\external\ReGS'),
    [string]$GaussianSplattingSource = (Join-Path $PSScriptRoot '..\..\external\gaussian-splatting'),
    [switch]$Force,
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\scene_env.ps1"
$ScriptName = 'prepare_work'
Initialize-SceneDirs

$git = (Get-Command git.exe).Source
$sources = @{ 'ReGS' = $ReGSSource; 'gaussian-splatting' = $GaussianSplattingSource }

function Remove-WorkCopy {
    param([Parameter(Mandatory)][string]$Path)
    # 只删数据目录 work\ 下的工作副本，防止路径配错时删到别处
    $full = [IO.Path]::GetFullPath($Path)
    $root = [IO.Path]::GetFullPath($SceneWorkDir).TrimEnd('\') + '\'
    if (-not $full.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) {
        throw "拒绝删除工作目录以外的路径：$full"
    }
    Remove-Item -LiteralPath $full -Recurse -Force
}

foreach ($name in $SceneRepos.Keys) {
    $repo = $SceneRepos[$name]
    $source = $sources[$name]
    $dest = Join-Path $SceneWorkDir $name
    if (-not (Test-Path -LiteralPath $source)) {
        throw "找不到 $name 的源：$source（子仓库没初始化时，给一个 bundle 或先 git submodule update --init）"
    }

    if (Test-Path -LiteralPath $dest) {
        if (-not $Force) {
            throw "工作副本已存在：$dest；要重建请加 -Force"
        }
        Invoke-SceneStep -Script $ScriptName -Step "remove-$name" -Action { Remove-WorkCopy -Path $dest }
    }

    # 关掉换行转换，工作副本与上游逐字节一致，补丁才能原样打上
    Invoke-SceneStep -Script $ScriptName -Step "clone-$name" -Action {
        Invoke-Native -FilePath $git -ArgumentList @(
            'clone', '--quiet', '--no-checkout',
            '--config', 'core.autocrlf=false', '--config', 'core.eol=lf',
            $source, $dest)
        Invoke-Native -FilePath $git -ArgumentList @('-C', $dest, 'checkout', '--quiet', '--detach', $repo.Commit)
        Invoke-Native -FilePath $git -ArgumentList @('-C', $dest, 'remote', 'set-url', 'origin', $repo.Url)
        $repo.Commit
    }

    $patchDir = Join-Path $PSScriptRoot ('patches\' + $repo.Patches)
    $patches = @(Get-ChildItem -LiteralPath $patchDir -Filter '*.patch' | Sort-Object Name | ForEach-Object { $_.FullName })
    if ($patches.Count -gt 0) {
        Invoke-SceneStep -Script $ScriptName -Step "patch-$name" -Action {
            Invoke-Native -FilePath $git -ArgumentList (@('-C', $dest) + $SceneGitIdentity + @('am', '--quiet', '--whitespace=nowarn') + $patches)
            ('{0} 个补丁' -f $patches.Count)
        }
    }
}

# ReGS 提交了 Linux 的构建产物；删除二进制的补丁会带上整个文件，超过仓库单文件上限，所以由脚本删除并提交
$regsDir = Join-Path $SceneWorkDir 'ReGS'
Invoke-SceneStep -Script $ScriptName -Step 'remove-artifacts-ReGS' -Action {
    Invoke-Native -FilePath $git -ArgumentList @('-C', $regsDir, 'rm', '-r', '--quiet',
        'submodules/simple-knn/build', 'submodules/simple-knn/simple_knn.egg-info')
    Invoke-Native -FilePath $git -ArgumentList (@('-C', $regsDir) + $SceneGitIdentity + @(
        'commit', '--quiet', '-m', 'Remove committed Linux build artifacts of simple-knn'))
}

# 源码树哈希：两次准备的结果相同，这里的哈希就相同；编译产物不进 Git，不影响它
$manifest = @()
foreach ($name in $SceneRepos.Keys) {
    $dest = Join-Path $SceneWorkDir $name
    $tree = Get-NativeOutput -FilePath $git -ArgumentList @('-C', $dest, 'rev-parse', 'HEAD^{tree}')
    $dirty = Get-NativeOutput -FilePath $git -ArgumentList @('-C', $dest, 'status', '--porcelain', '--untracked-files=no')
    if ($dirty) {
        throw "$name 的工作副本有已跟踪文件被改动：$dirty"
    }
    $manifest += ('{0} pinned={1} tree={2}' -f $name, $SceneRepos[$name].Commit, $tree)
}
$manifestPath = Join-Path $SceneLogsDir 'source-trees.txt'
[IO.File]::WriteAllText($manifestPath, (($manifest -join "`n") + "`n"), (New-Object Text.UTF8Encoding $false))
Write-SceneLog -Script $ScriptName -Step 'source-trees' -Status 'ok' -Detail ($manifest -join '; ')

if (-not $SkipBuild) {
    if (-not (Test-Path -LiteralPath $ScenePython)) {
        throw "regs 环境不存在：$ScenePython；先运行 setup_env.ps1"
    }
    Invoke-SceneStep -Script $ScriptName -Step 'load-vs-env' -Action { Import-SceneVsEnv }

    # 非可编辑安装，关掉构建隔离，才能用环境里已装好的 torch 编译
    foreach ($ext in @('submodules\diff-gaussian-rasterization', 'submodules\simple-knn')) {
        $extDir = Join-Path $regsDir $ext
        Invoke-SceneStep -Script $ScriptName -Step ('build-' + (Split-Path $ext -Leaf)) -Action {
            Invoke-Native -FilePath $ScenePython -ArgumentList @(
                '-m', 'pip', 'install', '--disable-pip-version-check',
                '--no-build-isolation', '--no-deps', '--force-reinstall', $extDir)
        }
    }
}

'PREPARE_WORK_DONE'
