[CmdletBinding(SupportsShouldProcess)]
param()
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'tools\InstallCommon.ps1')
$task=Get-DutyTask
Assert-DutyTarget $task
if(!(Test-Path -LiteralPath $marker -PathType Leaf)){throw 'Не найдена установка «Дежурного по Codex».'}
if(!$PSCmdlet.ShouldProcess($root,'Удалить задание, ярлык, программу и файл выбора режима')){return}
if($task){
    Stop-DutyTask
    Unregister-ScheduledTask -TaskName $taskName -TaskPath '\' -Confirm:$false
}
if((Test-Path -LiteralPath $linkPath) -and $wsh.CreateShortcut($linkPath).TargetPath -eq $exe){Remove-Item -LiteralPath $linkPath}
foreach($file in @($exe,$iconFile,$modeFile)){
    if(Test-Path -LiteralPath $file -PathType Leaf){Remove-Item -LiteralPath $file}
}
'Дежурный удалён. Журнал, маркер установки и настройки пользователя сохранены. Codex и WireSock не изменены.'
