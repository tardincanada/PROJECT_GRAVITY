param(
  [Parameter(Mandatory)][string]$Method,      # ex.: Gravity.SimTest.Run, Gravity.BuildGame.Run ou none (só importar/compilar)
  [Parameter(Mandatory)][string]$Tag,
  [string]$Extra = "",
  [int]$MaxMin = 60,
  [double]$CpuLimit = 90,
  [double]$GpuLimit = 83
)
# Roda o Unity em batchmode neste projeto e registra CPU/GPU a cada 10 s (CSV em TestOutput\logs).
# Fecha SÓ o Unity que ele abriu (e os filhos) se CPU > 90 °C, GPU > 83 °C, sem leitura de temperatura ou tempo limite.
$ErrorActionPreference = "Continue"
$project = Split-Path -Parent $PSScriptRoot
$unity = "C:\Program Files\Unity\Hub\Editor\6000.3.29f1\Editor\Unity.exe"
$outDir = Join-Path $project "TestOutput\logs"; New-Item -ItemType Directory -Force $outDir | Out-Null
$log = Join-Path $outDir "$Tag.log"; $csv = Join-Path $outDir "$Tag.csv"
"tempo_s,cpu_c,gpu_c,gpu_uso_pct" | Out-File $csv -Encoding utf8
$uargs = "-batchmode -projectPath `"$project`" $(if($Method -ne 'none'){"-executeMethod $Method"} else {"-quit"}) -logFile `"$log`" $Extra"
$p = Start-Process $unity -ArgumentList $uargs -PassThru
$t0 = Get-Date; $abort = ""

function Stop-Tree([int]$id) {
  Get-CimInstance Win32_Process -Filter "ParentProcessId=$id" -ErrorAction SilentlyContinue | ForEach-Object { Stop-Tree $_.ProcessId }
  Stop-Process -Id $id -Force -ErrorAction SilentlyContinue
}

while (-not $p.HasExited) {
  $out = & powershell -NoProfile -ExecutionPolicy Bypass -File C:\experimentos\hwinfo_temp.ps1 2>&1 | Out-String
  $cpu = $null; if ($out -match 'Tctl/Tdie\) = ([\d\.]+)') { $cpu = [double]$Matches[1] }
  $gpu = $null; $gu = ""
  $g = (& nvidia-smi --query-gpu=temperature.gpu,utilization.gpu --format=csv,noheader,nounits 2>$null)
  if ($g -match '^\s*(\d+)\s*,\s*(\d+)') { $gpu = [double]$Matches[1]; $gu = $Matches[2] }
  $el = [math]::Round(((Get-Date) - $t0).TotalSeconds)
  "$el,$cpu,$gpu,$gu" | Out-File $csv -Append -Encoding utf8
  if ($cpu -eq $null -or $gpu -eq $null) { $abort = "SEM LEITURA (cpu=$cpu gpu=$gpu)" }
  elseif ($cpu -gt $CpuLimit) { $abort = "CPU $cpu C > $CpuLimit" }
  elseif ($gpu -gt $GpuLimit) { $abort = "GPU $gpu C > $GpuLimit" }
  elseif ($el -gt $MaxMin * 60) { $abort = "tempo limite $MaxMin min" }
  if ($abort) { Stop-Tree $p.Id; break }
  Start-Sleep 10
}
$p.WaitForExit(30000) | Out-Null
$rows = Import-Csv $csv | Where-Object { $_.cpu_c -ne '' }
$c = ($rows | ForEach-Object { [double]$_.cpu_c } | Measure-Object -Maximum -Average)
$g = ($rows | ForEach-Object { [double]$_.gpu_c } | Measure-Object -Maximum)
$code = $null; try { $code = $p.ExitCode } catch {}
"RESULT tag=$Tag exit=$code abort='$abort' dur_s=$([math]::Round(((Get-Date)-$t0).TotalSeconds)) cpuMax=$($c.Maximum) cpuAvg=$([math]::Round($c.Average,1)) gpuMax=$($g.Maximum) amostras=$($rows.Count)"
