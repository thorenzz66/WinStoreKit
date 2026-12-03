Add-Type -AssemblyName System.Drawing

$ps1Path = Join-Path $PSScriptRoot "Store_Direct_Offline.ps1"
if (-not (Test-Path $ps1Path)) {
    Write-Host "ERROR: Store_Direct_Offline.ps1 not found in $PSScriptRoot" -ForegroundColor Red
    pause
    exit 1
}

# Generate a clean 64x64 Windows 11 WinStoreKit icon (.ico)
$icoPath = Join-Path $env:TEMP "WinStoreKit.ico"
$bmp = New-Object System.Drawing.Bitmap(64, 64)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)

$bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Point(0, 0)),
    (New-Object System.Drawing.Point(64, 64)),
    [System.Drawing.Color]::FromArgb(255, 0, 120, 212),
    [System.Drawing.Color]::FromArgb(255, 0, 188, 212)
)
$g.FillRectangle($bgBrush, 4, 4, 56, 56)

$borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(220, 255, 255, 255), 2.5)
$g.DrawRectangle($borderPen, 5, 5, 54, 54)

$font = New-Object System.Drawing.Font("Segoe UI", 18, [System.Drawing.FontStyle]::Bold)
$txtBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
$sf = New-Object System.Drawing.StringFormat
$sf.Alignment = [System.Drawing.StringAlignment]::Center
$sf.LineAlignment = [System.Drawing.StringAlignment]::Center
$g.DrawString("WSK", $font, $txtBrush, (New-Object System.Drawing.RectangleF(0, 0, 64, 64)), $sf)
$g.Dispose()

$msPng = New-Object System.IO.MemoryStream
$bmp.Save($msPng, [System.Drawing.Imaging.ImageFormat]::Png)
$pngBytes = $msPng.ToArray()
$msPng.Dispose()
$bmp.Dispose()

$fsIco = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fsIco)
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]1)
$bw.Write([byte]64)
$bw.Write([byte]64)
$bw.Write([byte]0)
$bw.Write([byte]0)
$bw.Write([uint16]1)
$bw.Write([uint16]32)
$bw.Write([uint32]$pngBytes.Length)
$bw.Write([uint32]22)
$bw.Write($pngBytes)
$bw.Close()
$fsIco.Close()

$scriptBytes = [System.IO.File]::ReadAllBytes($ps1Path)
$base64Script = [Convert]::ToBase64String($scriptBytes)

$csCode = @"
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;

[assembly: AssemblyTitle("WinStoreKit v1.0 - Offline Store Builder")]
[assembly: AssemblyDescription("WinStoreKit v1.0 - Direct Microsoft Store Offline Package Builder (Made by Thorenzz)")]
[assembly: AssemblyCompany("Thorenzz")]
[assembly: AssemblyProduct("WinStoreKit")]
[assembly: AssemblyVersion("1.0.0.0")]

class Program {
    static void Main(string[] args) {
        Console.Title = "WinStoreKit v1.0 - Made by Thorenzz";
        string exeDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        string tempPs1 = Path.Combine(Path.GetTempPath(), "WinStoreKit_" + Guid.NewGuid().ToString("N") + ".ps1");
        try {
            byte[] raw = Convert.FromBase64String("$base64Script");
            string content = Encoding.UTF8.GetString(raw);
            content = content.Replace("`$PSScriptRoot", "'" + exeDir.Replace("'", "''") + "'");
            File.WriteAllText(tempPs1, content, Encoding.UTF8);

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = "powershell.exe";
            psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + tempPs1 + "\"";
            psi.UseShellExecute = false;
            psi.WorkingDirectory = exeDir;

            using (Process p = Process.Start(psi)) {
                p.WaitForExit();
            }
        } finally {
            try { if (File.Exists(tempPs1)) File.Delete(tempPs1); } catch {}
        }
    }
}
"@

$manifestXml = @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0">
  
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v2">
    <security>
      <requestedPrivileges xmlns="urn:schemas-microsoft-com:asm.v3">
        <requestedExecutionLevel level="requireAdministrator" uiAccess="false"/>
      </requestedPrivileges>
    </security>
  </trustInfo>
</assembly>
'@

$csPath = Join-Path $env:TEMP "WinStoreKitWrapper.cs"
$manPath = Join-Path $env:TEMP "WinStoreKitWrapper.manifest"
$outExe = Join-Path $PSScriptRoot "WinStoreKit.exe"

Set-Content -Path $csPath -Value $csCode -Encoding UTF8
Set-Content -Path $manPath -Value $manifestXml -Encoding UTF8

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:exe /optimize+ /win32icon:"$icoPath" /win32manifest:"$manPath" /out:"$outExe" "$csPath"

Remove-Item $csPath, $manPath, $icoPath -Force -ErrorAction SilentlyContinue

if (Test-Path $outExe) {
    Write-Host "SUCCESS! Built standalone WinStoreKit.exe v1.0: $outExe" -ForegroundColor Green
} else {
    Write-Host "Build failed." -ForegroundColor Red
}
pause