# Run in PowerShell 7 against the release DLL. No game installation required.
param([string]$Dll = "$PSScriptRoot/../BeatSaberCinema/bin/Release/BeatSaberCinema.dll")
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Dll))
$type = $assembly.GetType('BeatSaberCinema.CinemaStageDetector', $true)
$detect = $type.GetMethod('HasScreenControl', 40)
function Test-Selector([string]$Json, [bool]$Expected) {
    if ($detect.Invoke($null, @($Json)) -ne $Expected) { throw "Unexpected result for $Json" }
}
Test-Selector '{"_customData":{"_environment":[{"_id":"CinemaScreen","_track":"a"}]}}' $true
Test-Selector '{"customData":{"environment":[{"id":"Laser"},{"lookupMethod":"Regex","id":"CinemaScreen$","duplicate":1}]}}' $true
Test-Selector '{"customData":{"environment":[{"lookupMethod":"Regex","id":"Cinema(Screen|Panel)$","position":[0,1,2]}]}}' $true
Test-Selector '{"customData":{"environment":[{"lookupMethod":"Regex","id":"CinemaScreen[","track":"a"}]}}' $false
Test-Selector '{"customData":{"environment":[{"id":"HideCinemaScreen","active":false}]}}' $false
Test-Selector '{"customData":{"environment":[{"id":"CinemaScreen"}]}}' $false
Test-Selector '{"customData":{"customEvents":[{"id":"CinemaScreen","track":"a"}]}}' $false
Test-Selector '{"customData":{"environment":[{"id":"Laser","track":"CinemaScreen"}]}}' $false
Test-Selector '{"customData":{"environment":[{"id":".*","lookupMethod":"Regex","track":"a"}]}}' $false

$folder = [IO.Directory]::CreateTempSubdirectory().FullName
try {
    $method = $type.GetMethod('UsesScreen', 40)
    $info = '{"difficultyBeatmaps":[{"characteristic":"Lawless","difficulty":"Expert","beatmapDataFilename":"show.dat"},{"characteristic":"Standard","difficulty":"Expert","beatmapDataFilename":"plain.dat"}]}'
    [IO.File]::WriteAllText("$folder/Info.dat", $info)
    [IO.File]::WriteAllText("$folder/show.dat", '{"customData":{"environment":[{"id":"CinemaScreen","track":"a"}]}}')
    [IO.File]::WriteAllText("$folder/plain.dat", '{}')
    if (!$method.Invoke($null, @($folder,'Lawless','Expert'))) { throw 'Missed Lawless' }
    if ($method.Invoke($null, @($folder,'Standard','Expert'))) { throw 'Characteristic mismatch' }
    if ($method.Invoke($null, @($folder,'Lawless','Hard'))) { throw 'Difficulty mismatch' }
    [IO.File]::WriteAllText("$folder/show.dat", '{}')
    if (!$method.Invoke($null, @($folder,'Lawless','Expert'))) { throw 'Cache miss' }
    $type.GetMethod('Clear', 40).Invoke($null, @())
    if ($method.Invoke($null, @($folder,'Lawless','Expert'))) { throw 'Stale cache' }
} finally {
    foreach ($name in 'Info.dat','show.dat','plain.dat') { [IO.File]::Delete("$folder/$name") }
    [IO.Directory]::Delete($folder)
}
'14 detector checks passed'
