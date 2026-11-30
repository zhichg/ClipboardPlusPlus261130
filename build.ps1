param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'MSBuild.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw '未找到 Windows 自带的 64 位 .NET Framework 构建工具。' }
$nativeTools = 'D:\7-AIWorkspace\tools\mingw64\bin'
if (!(Test-Path -LiteralPath (Join-Path $nativeTools 'g++.exe'))) { throw '未找到 AI 工作区内的 MinGW C++ 编译器。' }
$output = if ($OutputDirectory) { [System.IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $projectRoot 'dist\Clipboard++' }
New-Item -ItemType Directory -Force -Path $output | Out-Null
$nativeBuild = Join-Path $projectRoot 'artifacts\native-build'
New-Item -ItemType Directory -Force -Path $nativeBuild | Out-Null
& (Join-Path $nativeTools 'windres.exe') (Join-Path $projectRoot 'src\agent.rc') '-I' (Join-Path $projectRoot 'src') '-O' 'coff' '-o' (Join-Path $nativeBuild 'agent.res.o')
if ($LASTEXITCODE -ne 0) { throw '原生资源编译失败。' }
& (Join-Path $nativeTools 'g++.exe') '-std=c++17' '-Os' '-s' '-static' '-municode' '-mwindows' '-ffunction-sections' '-fdata-sections' '-Wl,--gc-sections' (Join-Path $projectRoot 'src\agent.cpp') (Join-Path $nativeBuild 'agent.res.o') '-o' (Join-Path $output 'ClipboardAgent.exe') '-luser32' '-lshell32' '-lole32'
if ($LASTEXITCODE -ne 0) { throw '原生后台编译失败。' }
& $compiler (Join-Path $projectRoot 'ClipboardPlusPlus.csproj') '/nologo' '/verbosity:minimal' '/t:Rebuild' ('/p:OutputPath=' + $output.TrimEnd([char]92) + [char]92)
if ($LASTEXITCODE -ne 0) { throw '编译失败。' }
Copy-Item -LiteralPath (Join-Path $projectRoot 'README.md') -Destination (Join-Path $output '使用说明.md') -Force
foreach ($reportName in @('验证结果-暖纸界面.md', '验证结果-性能与隐私优化.md', '验证结果-窗口位置与大小记忆.md', '验证结果-全文字号与等大圆圈.md', '验证结果-紧凑顶部与圆形清单.md', '验证结果-记事本布局优化.md', '验证结果-富文本记事本.md', '验证结果-详情按钮统一布局.md', '验证结果-图片拖出与紧凑分组按钮.md', '验证结果-文件夹路径识别.md', '验证结果-记事本时间标签.md', '验证结果-记事本搜索自动定位.md', '验证结果-记事本排序与新建命名.md', '验证结果-顶部标签与自定义名称.md', '验证结果-多篇记事本.md', '验证结果-独立备注.md', '验证结果-圆角与菜单范围修复.md', '验证结果-菜单弹窗统一.md', '验证结果-侧栏精简.md', '验证结果-记事本功能.md', '验证结果-分组功能.md', '验证结果-1.3.1.md', '验证结果-1.3.0.md', '验证结果-1.2.1.md', '验证结果-1.2.md')) {
    $reportPath = Join-Path $projectRoot ('artifacts\' + $reportName)
    if (Test-Path -LiteralPath $reportPath) { Copy-Item -LiteralPath $reportPath -Destination (Join-Path $output '验证结果.md') -Force; break }
}
[System.IO.File]::WriteAllText((Join-Path $output '托盘启动.cmd'), "@echo off`r`nstart `"`" `"%~dp0Clipboard++.exe`" --minimized`r`n", [System.Text.Encoding]::ASCII)
Write-Output ('构建成功：' + (Join-Path $output 'Clipboard++.exe'))
