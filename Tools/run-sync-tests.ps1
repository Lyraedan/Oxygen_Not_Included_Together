<#
Runs the unit tests without the game. Build first.
  pwsh Tools/run-sync-tests.ps1
  pwsh Tools/run-sync-tests.ps1 -UpdateBaseline    after changing sync on purpose, rebuild afterwards
  pwsh Tools/run-sync-tests.ps1 -ShowOther         list the tests that are not in the baseline and why they fail here
#>
param([string]$Dll, [string]$GameLibs, [switch]$UpdateBaseline, [switch]$ShowOther)

$root = Split-Path $PSScriptRoot
$userProps = Join-Path $root 'Directory.Build.props.user'
if (-not $GameLibs -and (Test-Path $userProps)) {
	$GameLibs = ([xml](Get-Content $userProps -Raw)).Project.PropertyGroup.GameLibsFolder | Select-Object -First 1
}
if (-not $Dll) {
	$Dll = Get-ChildItem (Join-Path $root 'ONI_Together/bin') -Recurse -Filter ONI_Together.dll -ErrorAction SilentlyContinue |
		Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $Dll -or -not (Test-Path $Dll)) { Write-Error 'ONI_Together.dll not found. Build the solution first or pass -Dll.'; exit 2 }
if (-not $GameLibs -or -not (Test-Path $GameLibs)) { Write-Error 'Game libraries not found. Set GameLibsFolder or pass -GameLibs.'; exit 2 }

$script:candidates = {
	param($name)
	Join-Path $GameLibs "$name.dll"
	Join-Path (Split-Path $Dll) "$name.dll"
}
[AppDomain]::CurrentDomain.add_AssemblyResolve({
	param($s, $e)
	$name = ($e.Name -split ',')[0]
	foreach ($path in & $script:candidates $name) { if (Test-Path $path) { return [Reflection.Assembly]::LoadFrom($path) } }
	return $null
})

$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Dll).Path)
try { $null = $assembly.GetTypes() }
catch {
	$_.Exception.GetBaseException().LoaderExceptions | ForEach-Object Message | Sort-Object -Unique | Select-Object -First 5 | Write-Host
	Write-Error 'The mod does not load against these game libraries.'; exit 2
}
$baselineDir = Join-Path $root 'ONI_Together/DebugTools/UnitTests/Baseline'
$offlineFile = Join-Path $baselineDir 'offline-tests.txt'

$registry = $assembly.GetType('ONI_Together.DebugTools.UnitTestRegistry')
$registry.GetMethod('DiscoverTests').Invoke($null, @())
$tests = $registry.GetProperty('Tests').GetValue($null)
if ($tests.Count -eq 0) { Write-Error 'No tests found.'; exit 2 }
$results = foreach ($test in $tests) {
	$test.Run()
	[pscustomobject]@{ Name = $test.Name; Passed = $test.IsPassed; Message = $test.Message }
}

if ($UpdateBaseline) {
	$utf8 = [Text.UTF8Encoding]::new($false)
	$contract = $assembly.GetType('ONI_Together.DebugTools.UnitTests.SyncContractTests').GetMethod('DescribeContract').Invoke($null, @())
	$header = '# Written by Tools/run-sync-tests.ps1 -UpdateBaseline. A removed line means something is no longer synced.'
	[IO.File]::WriteAllText((Join-Path $baselineDir 'sync-contract.txt'), ((@($header) + $contract) -join "`n") + "`n", $utf8)
	$passed = $results | Where-Object { $_.Passed -or $_.Name -like 'Sync contract:*' } | ForEach-Object Name | Sort-Object -Unique
	$header = '# Written by Tools/run-sync-tests.ps1 -UpdateBaseline. These tests must pass without the game.'
	[IO.File]::WriteAllText($offlineFile, ((@($header) + $passed) -join "`n") + "`n", $utf8)
	Write-Host "Baseline updated: $($contract.Count) sync entries, $(@($passed).Count) tests. Review the diff, then rebuild."
	exit 0
}

if (-not (Test-Path $offlineFile)) { Write-Error 'offline-tests.txt is missing. Run with -UpdateBaseline first.'; exit 2 }
$required = @(Get-Content $offlineFile | Where-Object { $_ -and -not $_.StartsWith('#') })
$failed = 0
foreach ($name in $required) {
	$result = $results | Where-Object Name -eq $name | Select-Object -First 1
	if ($result -and $result.Passed) { continue }
	$failed++
	Write-Host "FAIL  $name" -ForegroundColor Red
	Write-Host "      $(if ($result) { $result.Message } else { 'test no longer exists' })"
}
$other = @($results | Where-Object { $_.Name -notin $required })
$new = @($other | Where-Object Passed)
$rest = @($other | Where-Object { -not $_.Passed })
if ($ShowOther) { $rest | Sort-Object Name | ForEach-Object { Write-Host "OTHER $($_.Name)`n      $($_.Message)" } }
Write-Host "$($required.Count - $failed) passed, $failed failed. $($rest.Count) others fail here, most need the running game (-ShowOther lists them)."
if ($new.Count) { Write-Host "$($new.Count) new tests pass, -UpdateBaseline makes them required: $(($new.Name | Sort-Object) -join '; ')" }
exit [int]($failed -gt 0)
