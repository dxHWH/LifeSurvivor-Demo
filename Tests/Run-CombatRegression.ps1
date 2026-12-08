[CmdletBinding()]
param([string]$UnityPath = 'C:/Program Files/Unity/Hub/Editor/2022.3.62f3/Editor/Unity.exe', [string]$OutputDirectory, [switch]$Wait, [int]$TimeoutMinutes = 15)
$ErrorActionPreference = 'Stop'
$sourceRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutputDirectory) { $OutputDirectory = Join-Path ([IO.Path]::GetTempPath()) ('LifeCombatRegression-' + [Guid]::NewGuid().ToString('N')) }
if (Test-Path -LiteralPath $OutputDirectory) { throw 'OutputDirectory must be new.' }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
foreach ($folder in @('Assets','Packages','ProjectSettings')) { Copy-Item -LiteralPath (Join-Path $sourceRoot $folder) -Destination $OutputDirectory -Recurse }
$testFolder = Join-Path $OutputDirectory 'Assets/Editor/CombatRegression'
New-Item -ItemType Directory -Path $testFolder -Force | Out-Null
Copy-Item -Path (Join-Path $PSScriptRoot 'Unity/Editor/*.cs') -Destination $testFolder
$log = Join-Path $OutputDirectory 'life-combat.log'
$result = Join-Path $OutputDirectory 'life-combat-results.txt'
$arguments = @('-batchmode','-nographics','-projectPath',('"' + $OutputDirectory + '"'),'-executeMethod','LifeCombatRegression.RunPlayMode','-logFile',('"' + $log + '"'))
$process = Start-Process -FilePath $UnityPath -ArgumentList $arguments -WindowStyle Hidden -PassThru
[pscustomobject]@{ ProcessId=$process.Id; Project=$OutputDirectory; Log=$log; Results=$result } | Format-List
if ($Wait) {
    $deadline = [DateTime]::UtcNow.AddMinutes($TimeoutMinutes)
    while (-not $process.WaitForExit(1000)) { if ([DateTime]::UtcNow -ge $deadline) { Stop-Process -Id $process.Id; throw "Timed out: $log" } }
    if (Test-Path -LiteralPath $result) { Get-Content -LiteralPath $result }
    if ($process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $result)) { throw "Validation failed; inspect $log" }
}
