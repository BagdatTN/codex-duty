# Shared ownership and safety checks for the per-user tray task.
$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
if(![Environment]::Is64BitProcess -or ![Security.Principal.WindowsPrincipal]::new($identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){
    throw 'Откройте 64-разрядный Windows PowerShell от имени администратора в своей учётной записи.'
}
$taskName='Дежурный по Codex'
$root=Join-Path ([Environment]::GetFolderPath('ProgramFiles')) $taskName
$exe=Join-Path $root 'CodexDuty.exe'
$iconFile=Join-Path $root 'CodexDuty-robot.ico'
$marker=Join-Path $root 'duty.install'
$modeFile=Join-Path $root 'duty.mode'
$data=Join-Path $root 'Data'
$statusFile=Join-Path $data 'status.txt'
$linkPath=Join-Path ([Environment]::GetFolderPath('Programs')) ($taskName+'.lnk')
$wsh=New-Object -ComObject WScript.Shell
$ownedFiles=@($exe,$iconFile,$marker,$modeFile)
$utf8=[Text.UTF8Encoding]::new($false)

function Get-DutyTask {
    # The root task list must be readable. A scheduler error is not an absent task.
    Get-ScheduledTask -ErrorAction Stop | Where-Object { $_.TaskPath -eq '\' -and $_.TaskName -eq $taskName }
}
function Assert-DutyTarget {
    param($Task)
    if($Task -and ($Task.Actions.Count -ne 1 -or $Task.Actions[0].Execute -ne $exe -or
        $Task.Actions[0].Arguments -ne '--tray' -or $Task.Description -notlike 'Дежурный по Codex · *' -or
        $Task.Principal.UserId -notin @($identity.Name,$identity.User.Value,$identity.Name.Split('\')[-1]))){
        throw 'Задание уже занято другой программой или пользователем.'
    }
    foreach($item in @($root,$data,$statusFile,$linkPath)+$ownedFiles) {
        if((Test-Path -LiteralPath $item) -and ((Get-Item -LiteralPath $item -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){
            throw 'Отказ от записи через ссылку или точку повторной обработки.'
        }
    }
    if((Test-Path -LiteralPath $root) -or $Task){
        if(!(Test-Path -LiteralPath $marker -PathType Leaf) -or
            [IO.File]::ReadAllText($marker).Trim() -notin @('Дежурный по Codex 1.2','Дежурный по Codex 1.3','Дежурный по Codex 1.4')){
            throw 'Не удалось подтвердить владельца папки установки.'
        }
    }
    if((Test-Path -LiteralPath $linkPath) -and $wsh.CreateShortcut($linkPath).TargetPath -ne $exe){
        throw 'Ярлык в меню «Пуск» принадлежит другой программе.'
    }
    if((Test-Path -LiteralPath $statusFile) -and (Select-String -LiteralPath $statusFile -Encoding UTF8 -Pattern '^switching=True$' -Quiet)){
        $live=Get-Process -Name CodexDuty -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
        if($live){throw 'Идёт переключение VPN. Дождитесь завершения и повторите попытку.'}
    }
}
function Stop-DutyTask {
    $old=Get-Process -Name CodexDuty -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
    Disable-ScheduledTask -TaskName $taskName -TaskPath '\' | Out-Null
    Stop-ScheduledTask -TaskName $taskName -TaskPath '\'
    if($old){ $old | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue }
    if(Get-Process -Name CodexDuty -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }){
        throw 'Не удалось остановить предыдущую версию программы.'
    }
}
