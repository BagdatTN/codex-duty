param([switch]$Preview,[switch]$Check)
$ErrorActionPreference='Stop'
if(![Environment]::Is64BitProcess){ throw 'Use 64-bit Windows PowerShell.' }
Push-Location -LiteralPath $PSScriptRoot
try {
$cs=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if(!(Test-Path -LiteralPath $cs -PathType Leaf)){throw 'Install or repair .NET Framework 4.8 first.'}
$flags=@('/nologo','/platform:x64','/optimize+','/codepage:65001','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Management.dll','/r:System.ServiceProcess.dll')
[void][IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'dist'))
$files=@(Get-ChildItem -LiteralPath 'src' -Filter '*.cs' | ForEach-Object {$_.FullName})
function Invoke-GuardianCompiler([string[]]$Params) {
    & $cs @flags @Params
    if($LASTEXITCODE -ne 0){throw 'Compilation failed'}
}
if($Preview -or $Check -or !(Test-Path -LiteralPath 'dist\CodexDuty.ico')){
    Invoke-GuardianCompiler (@('/main:Guardian.Preview','/win32manifest:app.manifest','/out:dist\Preview.exe','tests\Preview.cs')+$files)
    & '.\dist\Preview.exe'
    if($LASTEXITCODE -ne 0){throw 'Form preview failed'}
}
Invoke-GuardianCompiler (@('/target:winexe','/main:Guardian.Program','/win32manifest:app.manifest','/win32icon:dist\CodexDuty.ico','/out:dist\CodexDuty.exe')+$files)
foreach($helper in @('CheckChat','CheckWire')){
    Invoke-GuardianCompiler (@("/main:Guardian.$helper","/out:dist\$helper.exe","tests\$helper.cs")+$files)
}
if($Check){
    foreach($test in @('VpnPolicyTests','OtherTests','ModeTests','StoreTests','ChatWatchTests','ScheduleTests')) {
        $path='tests\'+$test+'.cs'
        if(!(Test-Path -LiteralPath $path)){ throw "Missing $path" }
        $main=if($test -eq 'VpnPolicyTests'){$test}else{'Guardian.'+$test}
        Invoke-GuardianCompiler (@("/main:$main","/out:dist\$test.exe",$path)+$files)
        & (Join-Path $PSScriptRoot "dist\$test.exe")
        if($LASTEXITCODE -ne 0){throw "$test failed"}
    }
}
Get-FileHash -LiteralPath '.\dist\CodexDuty.exe' -Algorithm SHA256 | Select-Object Algorithm,Hash
} finally { Pop-Location }
