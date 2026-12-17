# 一键跨平台自包含单文件打包脚本（Windows PowerShell）
# 支持目标平台：win-x64 / linux-x64 / linux-arm64（目标机无需安装 .NET 环境）

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectPath = Join-Path $scriptDir "DontBoomMe.Server.csproj"
$publishRoot = Join-Path $scriptDir "publish"

$rids = @("win-x64", "linux-x64", "linux-arm64")

foreach ($rid in $rids) {
    $outDir = Join-Path $publishRoot $rid
    Write-Host "========================================" -ForegroundColor Cyan
    Write-Host "正在构建自包含单文件服务端: $rid" -ForegroundColor Cyan
    Write-Host "输出目录: $outDir" -ForegroundColor Gray

    dotnet publish $projectPath `
        -c Release `
        -r $rid `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -o $outDir

    if ($LASTEXITCODE -ne 0) {
        throw "构建目标 $rid 失败！"
    }
}

Write-Host "========================================" -ForegroundColor Green
Write-Host "三平台独立单文件服务端全部打包完成！输出位于：$publishRoot" -ForegroundColor Green
