
using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace WinStoreKit.App;

public static class StoreUpdatePolicyManager
{
    private const string PolicyPath =
        @"SOFTWARE\Policies\Microsoft\WindowsStore";

    private const string BackupPath =
        @"SOFTWARE\WinStoreKit\StoreUpdateControl";

    private const string ValueName = "AutoDownload";

    private const int DisabledValue = 2;

    public static string GetStatus()
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(
                RegistryHive.LocalMachine,
                RegistryView.Registry64);

            using var policy = machine.OpenSubKey(PolicyPath);
            using var backup = machine.OpenSubKey(BackupPath);

            object? value = policy?.GetValue(
                ValueName,
                null,
                RegistryValueOptions.DoNotExpandEnvironmentNames);

            if (backup != null)
            {
                if (value is int current && current == DisabledValue)
                {
                    return "Disabled by WinStoreKit. Original setting saved; restore available.";
                }

                return "The policy has changed since WinStoreKit applied it. Restore is blocked to protect external changes.";
            }

            if (value == null)
            {
                return "Not configured by policy. Windows default behavior applies.";
            }

            if (value is int number)
            {
                return number switch
                {
                    2 => "Automatic Store app updates are disabled by an existing policy.",
                    4 => "Automatic Store app updates are allowed by an existing policy.",
                    _ => $"A different Store update policy is configured (value: {number})."
                };
            }

            return "A Store update policy exists with an unrecognized value.";
        }
        catch (Exception ex)
        {
            return $"Unable to read Store update policy: {ex.Message}";
        }
    }

    public static async Task<string> ApplyAsync()
    {
        return await RunElevatedAsync("Apply");
    }

    public static async Task<string> RestoreAsync()
    {
        return await RunElevatedAsync("Restore");
    }

    private static async Task<string> RunElevatedAsync(string action)
    {
        string directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinStoreKit");

        Directory.CreateDirectory(directory);

        string scriptPath = Path.Combine(
            directory,
            "StoreUpdateControl.ps1");

        string resultPath = Path.Combine(
            directory,
            "StoreUpdateControl-result.txt");

        if (File.Exists(resultPath))
            File.Delete(resultPath);

        await File.WriteAllTextAsync(
            scriptPath,
            PowerShellScript,
            new UTF8Encoding(true));

        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments =
                $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\" -Action {action} -ResultPath \"{resultPath}\"",
            UseShellExecute = true,
            Verb = "runas"
        };

        try
        {
            using Process? process = Process.Start(startInfo);

            if (process == null)
                return "Unable to start the administrator helper.";

            await Task.Run(() => process.WaitForExit());

            string result = File.Exists(resultPath)
                ? await File.ReadAllTextAsync(resultPath)
                : "The administrator helper finished without returning a result.";

            return result.Trim();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return "Administrator permission was cancelled. No changes were made.";
        }
        catch (Exception ex)
        {
            return $"Store update operation failed: {ex.Message}";
        }
        finally
        {
            if (File.Exists(resultPath))
                File.Delete(resultPath);
        }
    }

    private const string PowerShellScript = """
param(
    [ValidateSet('Apply', 'Restore')]
    [string]$Action,

    [string]$ResultPath
)

$ErrorActionPreference = 'Stop'

$PolicyPath = 'HKLM:\SOFTWARE\Policies\Microsoft\WindowsStore'
$BackupPath = 'HKLM:\SOFTWARE\WinStoreKit\StoreUpdateControl'
$ValueName = 'AutoDownload'
$DisabledValue = 2

function Get-RegistryValueOrNull([string]$Path, [string]$Name) {
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    $key = Get-Item -LiteralPath $Path
    if ($key.GetValueNames() -contains $Name) { return $key.GetValue($Name) }
    return $null
}
function Finish($Code, $Message) {
    Set-Content -LiteralPath $ResultPath -Value $Message -Encoding UTF8
    exit $Code
}

try {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)

    if (-not $principal.IsInRole(
        [Security.Principal.WindowsBuiltInRole]::Administrator)) {
        Finish 1 'Administrator privileges are required.'
    }

    if ($Action -eq 'Apply') {

        if (Test-Path $BackupPath) {
            if (Test-Path $PolicyPath) {
                $current = Get-RegistryValueOrNull -Path $PolicyPath -Name $ValueName

                if ($current -eq $DisabledValue) {
                    Finish 0 'Automatic Store app updates are already disabled by WinStoreKit.'
                }
            }

            Finish 2 'An existing WinStoreKit backup was found, but the current policy differs. No changes were made.'
        }

        $existing = $null

        if (Test-Path $PolicyPath) {
            $existing = Get-RegistryValueOrNull -Path $PolicyPath -Name $ValueName
        }

        if ($null -ne $existing) {
            Finish 3 "An existing Store update policy was found (value: $existing). WinStoreKit will not overwrite it."
        }

        $keyExisted = Test-Path $PolicyPath

        New-Item -Path $BackupPath -Force | Out-Null

        New-ItemProperty `
            -Path $BackupPath `
            -Name 'BackupVersion' `
            -PropertyType DWord `
            -Value 1 -Force | Out-Null

        New-ItemProperty `
            -Path $BackupPath `
            -Name 'PolicyKeyExisted' `
            -PropertyType DWord `
            -Value ([int]$keyExisted) -Force | Out-Null

        New-ItemProperty `
            -Path $BackupPath `
            -Name 'OriginalValueExisted' `
            -PropertyType DWord `
            -Value 0 -Force | Out-Null

        New-ItemProperty `
            -Path $BackupPath `
            -Name 'AppliedValue' `
            -PropertyType DWord `
            -Value $DisabledValue -Force | Out-Null

        try {
            New-Item -Path $PolicyPath -Force | Out-Null

            New-ItemProperty `
                -Path $PolicyPath `
                -Name $ValueName `
                -PropertyType DWord `
                -Value $DisabledValue -Force | Out-Null
        }
        catch {
            Remove-Item -Path $BackupPath -Recurse -Force `
                -ErrorAction SilentlyContinue
            throw
        }

        Finish 0 'Automatic Store app updates have been disabled. The original registry state has been saved.'
    }

    if ($Action -eq 'Restore') {

        if (-not (Test-Path $BackupPath)) {
            Finish 4 'No WinStoreKit backup was found. There is nothing to restore.'
        }

        $backup = Get-ItemProperty -Path $BackupPath

        if (-not (Test-Path $PolicyPath)) {
            Finish 5 'The Store policy key is missing. Restore was stopped to protect external changes.'
        }

        $current = Get-RegistryValueOrNull -Path $PolicyPath -Name $ValueName

        if ($current -ne $backup.AppliedValue) {
            Finish 6 'The Store update policy has changed externally. Restore was stopped to avoid overwriting that change.'
        }

        if ($backup.OriginalValueExisted -eq 1) {
            New-ItemProperty `
                -Path $PolicyPath `
                -Name $ValueName `
                -PropertyType DWord `
                -Value $backup.OriginalValue `
                -Force | Out-Null
        }
        else {
            Remove-ItemProperty `
                -Path $PolicyPath `
                -Name $ValueName `
                -Force
        }

        if ($backup.PolicyKeyExisted -eq 0) {
            $registryKey = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey(
                'SOFTWARE\Policies\Microsoft\WindowsStore',
                $false
            )

            if ($null -ne $registryKey) {
                $empty = (
                    $registryKey.ValueCount -eq 0 -and
                    $registryKey.SubKeyCount -eq 0
                )
                $registryKey.Dispose()

                if ($empty) {
                    Remove-Item -Path $PolicyPath -Force
                }
            }
        }

        Remove-Item -Path $BackupPath -Recurse -Force

        Finish 0 'The original Store update policy state has been restored.'
    }
}
catch {
    Finish 10 "Operation failed: $($_.Exception.Message)"
}
""";
}
