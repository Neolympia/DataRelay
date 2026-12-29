<#
.SYNOPSIS
Removes the DataRelay Windows service and everything it left on the machine.

.DESCRIPTION
Stops and deletes the service, its event log source and its program folder,
then removes the data and the profile of its virtual account.

The data folder holds the stations, the accounts, the audit log and the
private keys of the studio's and the OPC UA client's certificates. Removing
the profile deletes it, so the script asks for an explicit choice:
-KeepData copies the data first to a folder only administrators can open,
-DeleteData deletes it. What is encrypted in the copy opens for no one once
the service's account is gone, so it keeps the audit log but moves nothing to
another computer: for that, make the snapshot and the key copy from the
studio first.

Windows keeps the profile of a virtual account loaded from the service's first
start until the machine restarts, even after the service is deleted (seen on
Windows 11; not yet tried on Windows Server). The data goes at once; the
profile folder and its registry entry are removed by a task
that runs once at the next start, as SYSTEM, and then deletes itself.

.EXAMPLE
.\uninstall-service.ps1 -KeepData D:\DataRelay-backup

.EXAMPLE
.\uninstall-service.ps1 -DeleteData
#>
[CmdletBinding(DefaultParameterSetName = 'Ask', SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [Parameter(ParameterSetName = 'Keep', Mandatory = $true)]
    [string] $KeepData,

    [Parameter(ParameterSetName = 'Delete', Mandatory = $true)]
    [switch] $DeleteData,

    [string] $Name = 'DataRelay',

    # Used only when the service no longer exists; otherwise its own path decides.
    [string] $ProgramFolder
)

$ErrorActionPreference = 'Stop'

if ($PSCmdlet.ParameterSetName -eq 'Ask') {
    Write-Host @"
Nothing was removed. Choose what happens to DataRelay's data.

The data folder holds the stations, the user accounts (password hashes), the
audit log, and the private keys of DataRelay's certificates. Uninstalling
deletes it with the profile of the service's account.

  -KeepData <folder>   copy the data there first, readable by administrators
                       only, then remove everything. The copy holds the audit
                       log and personal data: keep it as safely as the machine
                       itself. Stations, credentials and private keys in it
                       open for no one once the service's account is gone: to
                       move them, make the snapshot and the key copy from
                       the studio before uninstalling.
  -DeleteData          delete the data with everything else. The audit log
                       cannot be recovered afterwards.
"@
    exit 1
}

$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script in a PowerShell opened as administrator.'
}

# A virtual account's SID is derived from the service name alone, so the
# profile can still be found once the service is gone.
function Get-VirtualAccountSid([string] $serviceName) {
    $sha1 = [Security.Cryptography.SHA1]::Create()
    $hash = $sha1.ComputeHash([Text.Encoding]::Unicode.GetBytes($serviceName.ToUpperInvariant()))
    $parts = 0..4 | ForEach-Object { [BitConverter]::ToUInt32($hash, $_ * 4) }
    'S-1-5-80-' + ($parts -join '-')
}

$sid = Get-VirtualAccountSid $Name
$profilePath = Join-Path $env:windir "ServiceProfiles\$Name"
$serviceKey = "HKLM:\SYSTEM\CurrentControlSet\Services\$Name"

# The folders DataRelay writes to: the default one in the profile, and any
# the service's settings moved elsewhere.
$dataFolders = [ordered]@{ 'profile' = Join-Path $profilePath 'AppData\Local\DataRelay' }
$service = Get-CimInstance Win32_Service -Filter "Name='$Name'"
if ($service) {
    $environment = (Get-ItemProperty $serviceKey -Name Environment -ErrorAction SilentlyContinue).Environment
    foreach ($line in @($environment)) {
        if ($line -match '^(DATARELAY_DATA|DATARELAY_CONFIG)=(.+)$') {
            $dataFolders[$Matches[1]] = $Matches[2]
        }
    }

    $executable = if ($service.PathName -match '^"([^"]+)"') { $Matches[1] } else { ($service.PathName -split ' ')[0] }
    $ProgramFolder = Split-Path $executable
}
# The program an update replaced, kept beside it by install-service.ps1.
$programFolders = @(if ($ProgramFolder) { $ProgramFolder; "$ProgramFolder.previous" }) |
    Where-Object { Test-Path -LiteralPath (Join-Path $_ 'DataRelay.exe') }
$dataFolders = $dataFolders.GetEnumerator() | Where-Object { Test-Path -LiteralPath $_.Value }

# Whoever took over the service's account may have put a link where its data
# was: followed, everything done here as administrator would be done to the
# folder it points at.
function Assert-NoLink([string] $path) {
    for ($at = [IO.Path]::GetFullPath($path); $at; $at = [IO.Path]::GetDirectoryName($at)) {
        if ((Test-Path -LiteralPath $at) -and ((Get-Item -LiteralPath $at -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "$at is a link, and what it points at may not be DataRelay's. No data was deleted: see where it leads, remove the link, and run this script again."
        }
    }
}
$dataFolders | ForEach-Object { Assert-NoLink $_.Value }

if ($KeepData) {
    if ((Test-Path -LiteralPath $KeepData) -and (Get-ChildItem -LiteralPath $KeepData -Force)) {
        throw "The folder $KeepData is not empty: name a new one."
    }
}

$plan = @("Service: $(if ($service) { $Name } else { "$Name (already deleted)" })")
$plan += $dataFolders | ForEach-Object { "Data ($($_.Key)): $($_.Value)" + $(if ($KeepData) { ', copied first' } else { ', DELETED' }) }
$plan += $programFolders | ForEach-Object { "Program: $_" }
$plan += "Profile: $profilePath"
Write-Host ($plan -join [Environment]::NewLine)
if (-not $PSCmdlet.ShouldProcess($Name, 'Remove DataRelay and the items above')) {
    exit 1
}

if ($service) {
    if ($service.State -ne 'Stopped') {
        Write-Host "Stopping $Name (runs in flight may take up to 75 seconds to answer)..."
        Stop-Service -Name $Name
    }
}

# The service goes only once the copy is made: its settings are what says, to a
# second run, where the data is.
if ($KeepData -and $dataFolders) {
    # Only administrators and SYSTEM, inherited by nothing above: the copy
    # holds private keys and personal data.
    New-Item -ItemType Directory -Force -Path $KeepData | Out-Null
    $acl = New-Object Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($trustee in 'S-1-5-32-544', 'S-1-5-18') {
        $identity = New-Object Security.Principal.SecurityIdentifier $trustee
        $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($identity, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')))
    }
    # An empty folder somebody else made stays theirs to open unless its owner
    # changes too.
    $acl.SetOwner((New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-544'))
    Set-Acl -LiteralPath $KeepData -AclObject $acl
    # Closed only now: a folder somebody put inside before would keep the
    # permissions they gave it.
    if (Get-ChildItem -LiteralPath $KeepData -Force) {
        throw "Somebody wrote in $KeepData meanwhile: name a new folder. No data was deleted."
    }

    foreach ($folder in $dataFolders) {
        Assert-NoLink $folder.Value
        $target = Join-Path $KeepData $folder.Key
        # /COPY:DAT leaves out each file's own permissions, which may let others
        # in, so every one takes the new folder's; robocopy fails from 8 up.
        robocopy $folder.Value $target /E /COPY:DAT /DCOPY:DAT /R:0 /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) {
            throw "Copying $($folder.Value) failed (robocopy $LASTEXITCODE). No data was deleted."
        }
        Write-Host "Data copied: $($folder.Value) -> $target"
    }
}

if ($service) {
    sc.exe delete $Name | Out-Null
    Write-Host "Service $Name deleted."
}

if ([Diagnostics.EventLog]::SourceExists($Name)) {
    [Diagnostics.EventLog]::DeleteEventSource($Name)
    Write-Host "Event log source $Name deleted."
}

# One setting's folder may lie inside another's, already deleted with it.
foreach ($folder in $dataFolders) {
    if (Test-Path -LiteralPath $folder.Value) {
        Assert-NoLink $folder.Value
        # A link goes as a link: following one would delete, as administrator,
        # whatever the one who could write here pointed it at.
        foreach ($link in @(Get-ChildItem -LiteralPath $folder.Value -Recurse -Force -Attributes ReparsePoint)) {
            if ($link.PSIsContainer) { [IO.Directory]::Delete($link.FullName) } else { [IO.File]::Delete($link.FullName) }
        }
        Remove-Item -LiteralPath $folder.Value -Recurse -Force
    }
    Write-Host "Data deleted: $($folder.Value)"
}

# This script is installed with the program, and PowerShell deletes no folder
# it stands in.
Set-Location -LiteralPath "$env:SystemDrive\"
[Environment]::CurrentDirectory = "$env:SystemDrive\"
foreach ($folder in $programFolders) {
    Remove-Item -LiteralPath $folder -Recurse -Force
    Write-Host "Program deleted: $folder"
}

$userProfile = Get-CimInstance Win32_UserProfile -Filter "SID='$sid'"
if (-not $userProfile) {
    Write-Host 'No profile left. DataRelay is removed.'
    exit 0
}
if (-not $userProfile.Loaded) {
    $userProfile | Remove-CimInstance
    Write-Host "Profile $profilePath removed. DataRelay is removed."
    exit 0
}

# At the next start, unless a service of the same name was installed again
# meanwhile: its profile is then in use and must stay. Right after the start
# the removal can fail while Windows is still starting its services (seen once
# a second after the profile service started), so it is tried for five
# minutes. A last failure goes to the Application log under Windows Script
# Host's source, which every Windows has and which shows the text as written:
# a source of DataRelay's own would be one more thing left behind.
$taskName = "DataRelay remove profile $Name"
$removal = @"
`$ErrorActionPreference = 'Stop'
for (`$attempt = 1; ; `$attempt++) {
    try {
        if (-not (Get-Service -Name '$Name' -ErrorAction SilentlyContinue)) {
            Get-CimInstance Win32_UserProfile -Filter "SID='$sid'" | Remove-CimInstance
        }
        break
    } catch {
        if (`$attempt -eq 10) {
            Write-EventLog -LogName Application -Source WSH -EntryType Error -EventId 0 -Message "DataRelay could not remove the profile $profilePath`: `$_"
            exit 1
        }
        Start-Sleep -Seconds 30
    }
}
Unregister-ScheduledTask -TaskName '$taskName' -Confirm:`$false
"@
$encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($removal))
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -NonInteractive -EncodedCommand $encoded"
$trigger = New-ScheduledTaskTrigger -AtStartup
$runAs = New-ScheduledTaskPrincipal -UserId 'S-1-5-18' -LogonType ServiceAccount -RunLevel Highest
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $runAs -Force | Out-Null

Write-Host @"
Windows keeps the profile $profilePath in use until the machine restarts.
At the next start the task '$taskName' removes it and then itself;
if it fails it stays, and the Application event log says why (source WSH).
"@
exit 0
