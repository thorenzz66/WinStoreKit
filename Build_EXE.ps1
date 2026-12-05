$ps1Path = Join-Path $PSScriptRoot "Store_Direct_Offline.ps1"
if (-not (Test-Path $ps1Path)) {
    Write-Host "ERROR: Store_Direct_Offline.ps1 not found in $PSScriptRoot" -ForegroundColor Red
    pause
    exit 1
}

$icoPath = Join-Path $PSScriptRoot "WinStoreKit.App\Assets\WinStoreKit.ico"
if (-not (Test-Path $icoPath)) {
    Write-Host "ERROR: WinStoreKit icon not found at $icoPath" -ForegroundColor Red
    pause
    exit 1
}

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
        <requestedExecutionLevel level="asInvoker" uiAccess="false"/>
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

Remove-Item $csPath, $manPath -Force -ErrorAction SilentlyContinue

if (Test-Path $outExe) {
    Write-Host "SUCCESS! Built standalone WinStoreKit.exe v1.0: $outExe" -ForegroundColor Green
} else {
    Write-Host "Build failed." -ForegroundColor Red
}
pause