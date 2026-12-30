[CmdletBinding()]
param(
    [ValidateSet('CodexOnly','WireSock')][string]$Mode,
    [string]$PrimaryProfile,
    [string]$BackupProfile,
    [switch]$CheckOnly
)
$ErrorActionPreference='Stop'
if(!$Mode){
    Write-Host '1. Только Codex. VPN и проверка сайтов выключены.'
    Write-Host '2. Codex + WireSock. Автоматическое восстановление VPN может временно прервать связь.'
    switch(Read-Host 'Выберите 1 или 2, Enter отменяет установку'){
        '1' { $Mode='CodexOnly' }
        '2' {
            $Mode='WireSock'
            $PrimaryProfile=Read-Host 'Точное имя основного профиля WireSock'
            $BackupProfile=Read-Host 'Имя резервного профиля или Enter, если он не нужен'
        }
        default { throw 'Установка отменена.' }
    }
}
if($Mode -eq 'CodexOnly'){
    if($PrimaryProfile -or $BackupProfile){throw 'В режиме «Только Codex» имена VPN не принимаются.'}
    $Mode='CodexOnly'
    $lines=@($Mode)
}else{
    if([string]::IsNullOrWhiteSpace($PrimaryProfile)){throw 'Укажите основной профиль WireSock.'}
    $Mode='WireSock'
    $profiles=@($PrimaryProfile)
    if($BackupProfile){$profiles+=$BackupProfile}
    $lines=@($Mode)+$profiles
}
. (Join-Path $PSScriptRoot 'tools\InstallCommon.ps1')
$existing=Get-DutyTask
Assert-DutyTarget $existing
$legacy=Get-ScheduledTask -TaskPath '\' -TaskName 'Codex Guardian' -ErrorAction SilentlyContinue
if($legacy){throw 'Найдено старое задание Codex Guardian. Сначала удалите его исходным деинсталлятором.'}
$source=Join-Path $PSScriptRoot 'dist\CodexDuty.exe'
$iconSource=Join-Path $PSScriptRoot 'dist\CodexDuty.ico'
# Always rebuild from the reviewed local checkout.
& (Join-Path $PSScriptRoot 'build.ps1') -Check
& (Join-Path $PSScriptRoot 'dist\CheckChat.exe')
if($LASTEXITCODE -ne 0){throw 'Проверка пакета OpenAI.Codex и прав запуска не прошла. Установка остановлена.'}
if($Mode -eq 'WireSock'){
    & (Join-Path $PSScriptRoot 'dist\CheckWire.exe') @profiles
    if($LASTEXITCODE -ne 0){throw 'Проверьте имена профилей, службу WireSock и обе настройки Kill Switch или выберите «Только Codex».'}
}
if($CheckOnly){
    Write-Host "OK · $Mode · проверка пройдена. Установленные файлы и задания не менялись."
    return
}

$existing=Get-DutyTask
Assert-DutyTarget $existing
$previous=@{}
foreach($file in $ownedFiles+@($linkPath,$statusFile)){
    if(Test-Path -LiteralPath $file -PathType Leaf){$previous[$file]=[IO.File]::ReadAllBytes($file)}
}
$previousXml=$null
if($existing){$previousXml=Export-ScheduledTask -TaskPath '\' -TaskName $taskName}
$action=New-ScheduledTaskAction -Execute $exe -Argument '--tray' -WorkingDirectory $root
$logon=New-ScheduledTaskTrigger -AtLogOn -User $identity.Name
$heartbeat=New-ScheduledTaskTrigger -Once -At ((Get-Date).AddMinutes(1)) -RepetitionInterval (New-TimeSpan -Minutes 1)
$principal=New-ScheduledTaskPrincipal -UserId $identity.Name -LogonType Interactive -RunLevel Highest
$options=New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1)
$description=if($Mode -eq 'WireSock'){'Дежурный по Codex · контроль Codex и WireSock'}else{'Дежурный по Codex · контроль Codex'}
$job=New-ScheduledTask -Action $action -Trigger @($logon,$heartbeat) -Settings $options -Principal $principal -Description $description
$registered=$false
$writing=$false
try {
    if($existing){ Stop-DutyTask }
    [void][IO.Directory]::CreateDirectory($data)
    $writing=$true
    [IO.File]::WriteAllText($marker,($taskName+' 1.4'),$utf8)
    [IO.File]::WriteAllLines($modeFile,[string[]]$lines,$utf8)
    Copy-Item -LiteralPath $source -Destination $exe -Force
    Copy-Item -LiteralPath $iconSource -Destination $iconFile -Force
    if((Get-FileHash -LiteralPath $exe).Hash -ne (Get-FileHash -LiteralPath $source).Hash){throw 'Копия программы не совпадает со сборкой.'}
    $lnk=$wsh.CreateShortcut($linkPath)
    $lnk.TargetPath=$exe
    $lnk.Arguments='--show'
    $lnk.Description=$taskName
    $lnk.WorkingDirectory=$root
    $lnk.IconLocation=$iconFile+',0'
    $lnk.Save()
    if(Test-Path -LiteralPath $statusFile){Remove-Item -LiteralPath $statusFile}
    Register-ScheduledTask -TaskPath '\' -TaskName $taskName -InputObject $job -Force:([bool]$existing) | Out-Null
    $registered=$true
    # An explicit install resumes the current logon even after "quit until logon".
    $key='HKCU:\Software\CodexGuardian'
    $stopped=Get-ItemPropertyValue -LiteralPath $key -Name StoppedLogon -ErrorAction SilentlyContinue
    if($stopped){Remove-ItemProperty -LiteralPath $key -Name StoppedLogon}
    Start-ScheduledTask -TaskName $taskName -TaskPath '\'
    $ok=$false
    for($n=0;$n -lt 45;$n++){
        Start-Sleep -Seconds 1
        if(!(Test-Path -LiteralPath $statusFile -PathType Leaf)){continue}
        $state=Get-Content -LiteralPath $statusFile -Encoding UTF8 -ErrorAction SilentlyContinue
        $live=@(Get-Process -Name CodexDuty -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })
        if($live.Count -eq 1 -and $state -contains "mode=$Mode" -and $state -match '^chatAt=20' -and
           (($Mode -eq 'CodexOnly' -and $state -contains 'vpnAt=disabled') -or ($Mode -eq 'WireSock' -and $state -match '^vpnAt=20'))){
            $ok=$true
            break
        }
    }
    if(!$ok){throw 'Нет подтверждения проверок после запуска. Проверьте журнал и сеанс Windows.'}
} catch {
    $problem=$_
    if($registered){
        Stop-DutyTask
        Unregister-ScheduledTask -TaskPath '\' -TaskName $taskName -Confirm:$false
        if($stopped){Set-ItemProperty -LiteralPath $key -Name StoppedLogon -Value $stopped}
    }
    if($writing){
        foreach($file in $ownedFiles+@($linkPath,$statusFile)){
            if($previous.ContainsKey($file)){[IO.File]::WriteAllBytes($file,$previous[$file])}
            elseif($file -ne $marker -and (Test-Path -LiteralPath $file -PathType Leaf)){Remove-Item -LiteralPath $file}
        }
    }
    if($previousXml){
        Register-ScheduledTask -TaskName $taskName -TaskPath '\' -Xml $previousXml -Force | Out-Null
        if($existing.State -eq 'Running'){Start-ScheduledTask -TaskName $taskName -TaskPath '\'}
    }
    throw $problem
}
[pscustomobject]@{Application=$taskName;Mode=$Mode;Installed=$exe;StartMenu=$linkPath;Task=(Get-DutyTask).State;Status=$statusFile}
