# Test helper: presses a button / tab / switch in the Lumis window by its visible text (UI Automation)
param([string[]]$Click, [string[]]$Id, [string]$SetId, [string]$Value, [string]$Proc = 'Lumis', [int]$Pause = 800)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$A = [System.Windows.Automation.AutomationElement]
$p = Get-Process $Proc -ErrorAction Stop | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
$root = $A::FromHandle($p.MainWindowHandle)
$tw = [System.Windows.Automation.TreeWalker]::ControlViewWalker
function Get-Clickable($el) {
  while ($el) {
    $n = $el.GetSupportedPatterns() | ForEach-Object { $_.ProgrammaticName }
    if ($n -match 'InvokePattern|SelectionItemPattern|TogglePattern') { return $el }
    $el = $tw.GetParent($el)
  }
}
foreach ($name in $Click) {
  $cond = New-Object System.Windows.Automation.PropertyCondition ($A::NameProperty), $name
  $el = $null
  foreach ($m in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
    if ($m.Current.IsOffscreen) { continue }
    $c = Get-Clickable $m
    if ($c -and $c.Current.IsEnabled) { $el = $c; break }
  }
  if (-not $el) { "NICHT GEFUNDEN: $name"; continue }
  $pats = $el.GetSupportedPatterns() | ForEach-Object { $_.ProgrammaticName }
  if ($pats -match 'SelectionItemPattern') { $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }
  elseif ($pats -match 'InvokePattern') { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
  else { $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
  "geklickt: $name"
  Start-Sleep -Milliseconds $Pause
}
foreach ($aid in $Id) {
  $cond = New-Object System.Windows.Automation.PropertyCondition ($A::AutomationIdProperty), $aid
  $el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
  if (-not $el) { "NICHT GEFUNDEN (Id): $aid"; continue }
  $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  "geklickt (Id): $aid"; Start-Sleep -Milliseconds $Pause
}
if ($SetId) {
  $cond = New-Object System.Windows.Automation.PropertyCondition ($A::AutomationIdProperty), $SetId
  $el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
  if ($el) { $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Value); "gesetzt: $SetId = $Value"; Start-Sleep -Milliseconds $Pause } else { "NICHT GEFUNDEN (Id): $SetId" }
}
