$ErrorActionPreference = "Stop"
$srcDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw "未找到 .NET Framework 4.x 编译器: $csc"
}

$outExe = Join-Path $srcDir "LiteRec.exe"
$sources = @(
    "NativeMethods.cs",
    "AppConfig.cs",
    "ImageExportHelper.cs",
    "MediaFoundationEncoder.cs",
    "WasapiAudioCapture.cs",
    "ScreenRecorderEngine.cs",
    "SelectionOverlayForm.cs",
    "RecordingBorderForm.cs",
    "FloatingToolbarForm.cs",
    "Program.cs"
) | ForEach-Object { Join-Path $srcDir $_ }

$icoPath = Join-Path $srcDir "LiteRec.ico"
$iconArg = if (Test-Path $icoPath) { "/win32icon:$icoPath" } else { "" }

& $csc /nologo /target:winexe /platform:x64 /optimize+ $iconArg `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /out:$outExe $sources

if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$fi = Get-Item $outExe
Write-Host ("编译成功: {0} ({1:N1} KB)" -f $fi.FullName, ($fi.Length / 1KB))
