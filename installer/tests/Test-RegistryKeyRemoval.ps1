#Requires -Version 5.1
<#
.SYNOPSIS
    Checks Remove-Ssap3RegistryKey (installer\Ssap3Setup.psm1). Runs without
    elevation, entirely under a random HKCU\Software\SSAP3-RegistryTest-* key that
    is removed at the end.

.DESCRIPTION
    Case 5 reproduces the update failure seen on 2026-12-06 and 2026-12-07. The
    parent key refuses write access, as HKLM\SOFTWARE did for an install started
    from a sandboxed tool, while the child key still allows DELETE. Remove-Item
    fails there. Remove-Ssap3RegistryKey must not fail.
#>
Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot '..\Ssap3Setup.psm1') -Force -DisableNameChecking -WarningAction SilentlyContinue

$script:failures = 0
function Assert-Check {
    param([string]$Name, [bool]$Condition)
    if ($Condition) { "PASS  $Name" } else { "FAIL  $Name"; $script:failures++ }
}

function Test-Throws {
    param([scriptblock]$Action)
    try { & $Action; return $false } catch { return $true }
}

# Get-Acl -LiteralPath does not resolve HKCU: paths in Windows PowerShell 5.1, so the
# ACL is changed through .NET, with only READ_CONTROL and WRITE_DAC. The deny entry
# does not block those rights, so the same call can also lift it again.
function Update-KeyRule {
    param([string]$SubKey, $Rule, [switch]$Remove)
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($SubKey,
        [Microsoft.Win32.RegistryKeyPermissionCheck]::ReadWriteSubTree,
        [System.Security.AccessControl.RegistryRights]'ReadPermissions, ChangePermissions')
    if ($null -eq $key) { return }
    try {
        $acl = $key.GetAccessControl()
        if ($Remove) { $acl.RemoveAccessRuleAll($Rule) } else { $acl.AddAccessRule($Rule) }
        $key.SetAccessControl($acl)
    }
    finally { $key.Close() }
}

$leaf = "SSAP3-RegistryTest-$([guid]::NewGuid().ToString('N').Substring(0, 8))"
$base = "HKCU:\Software\$leaf"
$user = [Security.Principal.WindowsIdentity]::GetCurrent().User
$denySetValue = New-Object System.Security.AccessControl.RegistryAccessRule(
    $user,
    [System.Security.AccessControl.RegistryRights]::SetValue,
    [System.Security.AccessControl.InheritanceFlags]::None,
    [System.Security.AccessControl.PropagationFlags]::None,
    [System.Security.AccessControl.AccessControlType]::Deny)

try {
    # 1. An empty key is deleted.
    New-Item -Path "$base\Empty" -Force | Out-Null
    Remove-Ssap3RegistryKey -Path "$base\Empty"
    Assert-Check 'deletes an empty key' (-not (Test-Path -LiteralPath "$base\Empty"))

    # 2. A missing key, or a missing parent, is not an error.
    Assert-Check 'a missing key is not an error' (-not (Test-Throws { Remove-Ssap3RegistryKey -Path "$base\Missing" }))
    Assert-Check 'a missing parent is not an error' (-not (Test-Throws { Remove-Ssap3RegistryKey -Path "$base\NoParent\Missing" }))

    # 3. A key with subkeys: refused without -Recurse, deleted with it.
    New-Item -Path "$base\Tree\Child" -Force | Out-Null
    $refused = Test-Throws { Remove-Ssap3RegistryKey -Path "$base\Tree" }
    Assert-Check 'refuses a key with subkeys without -Recurse' ($refused -and (Test-Path -LiteralPath "$base\Tree\Child"))
    Remove-Ssap3RegistryKey -Path "$base\Tree" -Recurse
    Assert-Check 'deletes a tree with -Recurse' (-not (Test-Path -LiteralPath "$base\Tree"))

    # 4. Paths it must never delete.
    foreach ($path in 'HKCU:\Software', 'HKLM:\SOFTWARE', 'HKCU:\', 'HKCU:', 'Cert:\CurrentUser\My\x', 'C:\Windows\x', 'HKCR:\x\y', 'HKCU:\Software\\x') {
        Assert-Check "refuses '$path'" (Test-Throws { Remove-Ssap3RegistryKey -Path $path })
    }
    Assert-Check 'HKCU:\Software is still there' (Test-Path -LiteralPath 'HKCU:\Software')

    # 5. The parent refuses write access; the child allows DELETE.
    New-Item -Path "$base\Locked\Product" -Force | Out-Null
    Update-KeyRule -SubKey "Software\$leaf\Locked" -Rule $denySetValue
    $removeItemError = $null
    try { Remove-Item -LiteralPath "$base\Locked\Product" -Force } catch { $removeItemError = $_.Exception.Message }
    Assert-Check 'reproduces the failure: Remove-Item is refused' ($null -ne $removeItemError -and (Test-Path -LiteralPath "$base\Locked\Product"))
    "      Remove-Item said: $removeItemError"
    Remove-Ssap3RegistryKey -Path "$base\Locked\Product"
    Assert-Check 'Remove-Ssap3RegistryKey deletes it (DELETE on the key is enough)' (-not (Test-Path -LiteralPath "$base\Locked\Product"))

    # 6. The real undo path for the product key. It needs elevation and runs only
    #    where SSAP3 is NOT installed (a CI runner), so it never touches an install.
    $elevated = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if (-not $elevated) { 'SKIP  undo of the product key (not elevated)' }
    elseif (Test-Path -LiteralPath $ProductRegistry) { "SKIP  undo of the product key ($ProductRegistry exists: SSAP3 is installed here)" }
    else {
        try {
            New-Item -Path $ProductRegistry -Force | Out-Null
            New-ItemProperty -LiteralPath $ProductRegistry -Name 'Version' -Value '0.0.0-test' -PropertyType String -Force | Out-Null
            $step = [pscustomobject]@{
                id = 1; type = 'RegistryValue'; status = 'applied'
                data = [pscustomobject]@{
                    path = $ProductRegistry; name = 'Version'; reason = 'test'
                    prior = [pscustomobject]@{ exists = $false; value = $null; kind = $null }
                }
            }
            Undo-Ssap3Step -Step $step
            Assert-Check 'undo removes the emptied product key' (-not (Test-Path -LiteralPath $ProductRegistry))
        }
        finally {
            if (Test-Path -LiteralPath $ProductRegistry) { Remove-Item -LiteralPath $ProductRegistry -Recurse -Force }
        }
    }
}
finally {
    # Lift the deny entry, then remove the whole test key.
    Update-KeyRule -SubKey "Software\$leaf\Locked" -Rule $denySetValue -Remove
    if (Test-Path -LiteralPath $base) { Remove-Item -LiteralPath $base -Recurse -Force }
    if (Test-Path -LiteralPath $base) { "FAIL  cleanup: remove $base by hand"; $script:failures++ }
}

if ($script:failures -gt 0) { "$($script:failures) check(s) failed."; exit 1 }
'All registry key removal checks passed.'
