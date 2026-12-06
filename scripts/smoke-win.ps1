param(
  [string]$ExePath = ".\win-ntf.exe",
  [int]$Port = 9876,
  [string]$ScreenshotPath = "",
  [int]$DurationMs = 8000,
  [string]$Variant = "success",
  [string]$Title = "win-ntf smoke",
  [string]$Text = "hello from smoke-win.ps1",
  [switch]$RemoveTempDir
)

$ErrorActionPreference = "Stop"

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Net.Http

Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class WinNtfSmokeWindows {
  [StructLayout(LayoutKind.Sequential)]
  public struct RECT { public int Left, Top, Right, Bottom; }

  [DllImport("user32.dll")]
  public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

  [DllImport("user32.dll")]
  public static extern bool SetProcessDpiAwarenessContext(IntPtr context);

  public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

  [DllImport("user32.dll")]
  public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

  [DllImport("user32.dll")]
  public static extern IntPtr GetForegroundWindow();

  [DllImport("user32.dll")]
  public static extern bool IsWindowVisible(IntPtr hWnd);

  [DllImport("user32.dll")]
  public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

  [DllImport("user32.dll", CharSet = CharSet.Unicode)]
  public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

  public static List<IntPtr> VisibleWindowsForProcess(uint targetProcessId, string title) {
    var windows = new List<IntPtr>();
    EnumWindows((hWnd, lParam) => {
      uint processId;
      GetWindowThreadProcessId(hWnd, out processId);
      if (processId == targetProcessId && IsWindowVisible(hWnd)) {
        var builder = new StringBuilder(256);
        GetWindowText(hWnd, builder, builder.Capacity);
        if (builder.ToString() == title) {
          windows.Add(hWnd);
        }
      }
      return true;
    }, IntPtr.Zero);
    return windows;
  }
}
"@

function Save-Screenshot([string]$Path) {
  Add-Type -AssemblyName System.Windows.Forms
  Add-Type -AssemblyName System.Drawing

  $bounds = [System.Windows.Forms.SystemInformation]::VirtualScreen
  $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
  $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
  try {
    $graphics.CopyFromScreen($bounds.Left, $bounds.Top, 0, 0, $bounds.Size)
    $directory = Split-Path -Parent $Path
    if ($directory) {
      New-Item -ItemType Directory -Force -Path $directory | Out-Null
    }
    $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
  } finally {
    $graphics.Dispose()
    $bitmap.Dispose()
  }
}

function Wait-VisiblePopup([int]$ProcessId) {
  for ($i = 0; $i -lt 40; $i++) {
    $windows = [WinNtfSmokeWindows]::VisibleWindowsForProcess([uint32]$ProcessId, "win-ntf")
    if ($windows.Count -gt 0) {
      Write-Host "Visible dock detected: $($windows[0])"
      return $windows[0]
    }

    Start-Sleep -Milliseconds 250
  }

  throw "visible win-ntf dock did not appear before timeout"
}

function Count-WaveMatches([string]$Joined, [string[]]$Candidates) {
  foreach ($candidate in $Candidates) {
    $matched = 0
    $idx = 0
    while (($pos = $Joined.IndexOf($candidate, $idx, [System.StringComparison]::Ordinal)) -ge 0) {
      $matched++
      $idx = $pos + $candidate.Length
    }
    if ($matched -gt 0) {
      return $matched
    }
  }
  return 0
}

function Wait-RepoRows([IntPtr]$Window, [string]$Repo, [int]$Expected) {
  $typeCondition = New-Object System.Windows.Automation.PropertyCondition (
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::Text)

  $waveCandidates = [System.Collections.Generic.List[string]]::new()
  foreach ($maxChars in @(14, 10)) {
    $text = if ($Repo.Length -gt $maxChars) { $Repo.Substring(0, $maxChars - 1) + [char]0x2026 } else { $Repo }
    if (-not $waveCandidates.Contains($text)) {
      $waveCandidates.Add($text)
    }
  }
  $candidateArray = @($waveCandidates | Sort-Object { $_.Length } -Descending)

  $cacheRequest = New-Object System.Windows.Automation.CacheRequest
  $cacheRequest.Add([System.Windows.Automation.AutomationElement]::NameProperty)
  $cacheRequest.TreeScope = [System.Windows.Automation.TreeScope]::Element

  $actual = 0
  for ($i = 0; $i -lt 20; $i++) {
    $scope = $cacheRequest.Activate()
    try {
      $nodes = [System.Windows.Automation.AutomationElement]::FromHandle($Window).FindAll(
        [System.Windows.Automation.TreeScope]::Descendants,
        $typeCondition)
    } finally {
      $scope.Dispose()
    }

    $count = 0
    $singleCharRun = [System.Text.StringBuilder]::new()
    foreach ($node in $nodes) {
      $name = $node.Cached.Name
      if ($null -eq $name) { continue }

      if ($name.Length -eq 1) {
        [void]$singleCharRun.Append($name)
      } else {
        if ($singleCharRun.Length -gt 0) {
          $count += Count-WaveMatches $singleCharRun.ToString() $candidateArray
          [void]$singleCharRun.Clear()
        }
        if ($name -eq $Repo) {
          $count++
        }
      }
    }

    if ($singleCharRun.Length -gt 0) {
      $count += Count-WaveMatches $singleCharRun.ToString() $candidateArray
    }

    $actual = $count
    if ($actual -eq $Expected) { return }
    Start-Sleep -Milliseconds 100
  }
  throw "repository row count was $actual, expected $Expected"
}

function Get-ScrollablePattern([IntPtr]$Window) {
  $elements = [System.Windows.Automation.AutomationElement]::FromHandle($Window).FindAll(
    [System.Windows.Automation.TreeScope]::Descendants,
    [System.Windows.Automation.Condition]::TrueCondition)
  foreach ($element in $elements) {
    $pattern = $null
    if ($element.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$pattern) -and
        ($pattern.Current.VerticallyScrollable -or $pattern.Current.HorizontallyScrollable)) {
      return $pattern
    }
  }
  throw "long session list has no scrollable viewport"
}

if (-not (Test-Path $ExePath)) {
  throw "win-ntf executable not found: $ExePath"
}

[void][WinNtfSmokeWindows]::SetProcessDpiAwarenessContext([IntPtr](-4))
$foregroundBefore = [WinNtfSmokeWindows]::GetForegroundWindow()
$process = Start-Process -FilePath $ExePath -PassThru
try {
  $healthUrl = "http://127.0.0.1:$Port/health"
  $notifyUrl = "http://127.0.0.1:$Port/notify"
  $stateUrl = "http://127.0.0.1:$Port/state"

  $ready = $false
  for ($i = 0; $i -lt 30; $i++) {
    try {
      $health = Invoke-RestMethod -Uri $healthUrl -Method Get -TimeoutSec 2
      if ($health -eq "ok") {
        $ready = $true
        break
      }
    } catch {
      Start-Sleep -Milliseconds 500
    }
  }

  if (-not $ready) {
    throw "health endpoint did not return ok within timeout"
  }

  $startupWindow = Wait-VisiblePopup $process.Id
  $rect = New-Object WinNtfSmokeWindows+RECT
  if (-not [WinNtfSmokeWindows]::GetWindowRect($startupWindow, [ref]$rect)) {
    throw "failed to get startup window rectangle"
  }
  $width = $rect.Right - $rect.Left
  $height = $rect.Bottom - $rect.Top
  if (-not (($width -eq 6 -and $height -eq 30) -or ($width -eq 30 -and $height -eq 6))) {
    throw "unexpected startup edge bar size: ${width}x${height}"
  }
  Write-Host "PASS startup edge bar"

  $body = @{ title = $Title; text = $Text; variant = $Variant; durationMs = $DurationMs; repo = "win-ntf-smoke" } | ConvertTo-Json -Compress
  $response = Invoke-WebRequest -UseBasicParsing -Uri $notifyUrl -Method Post -ContentType "application/json" -Body $body -TimeoutSec 5
  if ($response.StatusCode -ne 202) {
    throw "notify endpoint returned $($response.StatusCode), expected 202"
  }

  foreach ($session in @(@{ sessionId = "smoke-a"; state = "working" }, @{ sessionId = "smoke-b"; state = "blocked" })) {
    $stateBody = @{ repo = "win-ntf-smoke"; sessionId = $session.sessionId; seq = 1; app = "smoke"; state = $session.state } | ConvertTo-Json -Compress
    $stateResponse = Invoke-WebRequest -UseBasicParsing -Uri $stateUrl -Method Post -ContentType "application/json" -Body $stateBody -TimeoutSec 5
    if ($stateResponse.StatusCode -ne 202) {
      throw "state $($session.state) endpoint returned $($stateResponse.StatusCode), expected 202"
    }
  }

  $dockWindow = Wait-VisiblePopup $process.Id
  Wait-RepoRows $dockWindow "win-ntf-smoke" 2
  Write-Host "PASS independent sessions in the same repository"
  $foregroundAfter = [WinNtfSmokeWindows]::GetForegroundWindow()
  if ($foregroundAfter -ne $foregroundBefore -and $foregroundAfter -eq $dockWindow) {
    throw "win-ntf dock took foreground focus"
  }

  if ($ScreenshotPath -ne "") {
    Save-Screenshot $ScreenshotPath
    if (-not (Test-Path $ScreenshotPath)) {
      throw "screenshot was not created: $ScreenshotPath"
    }
    if ((Get-Item $ScreenshotPath).Length -le 0) {
      throw "screenshot is empty: $ScreenshotPath"
    }
    Write-Host "Screenshot saved to $ScreenshotPath"
  }

  $closeBody = @{ repo = "win-ntf-smoke"; sessionId = "smoke-b"; seq = 2; app = "smoke"; state = "closed" } | ConvertTo-Json -Compress
  $closeResponse = Invoke-WebRequest -UseBasicParsing -Uri $stateUrl -Method Post -ContentType "application/json" -Body $closeBody -TimeoutSec 5
  if ($closeResponse.StatusCode -ne 202) {
    throw "state closed endpoint returned $($closeResponse.StatusCode), expected 202"
  }
  Wait-RepoRows $dockWindow "win-ntf-smoke" 1
  Write-Host "PASS closing one session preserves the other"

  $client = $null
  $contents = [System.Collections.Generic.List[System.Net.Http.StringContent]]::new()
  $tasks = [System.Collections.Generic.List[System.Threading.Tasks.Task[System.Net.Http.HttpResponseMessage]]]::new()
  try {
    $client = [System.Net.Http.HttpClient]::new()
    for ($i = 0; $i -lt 128; $i++) {
      $scrollBody = @{ repo = "win-ntf-scroll-smoke"; sessionId = "scroll-$i"; seq = 1; app = "smoke"; state = "working" } | ConvertTo-Json -Compress
      $content = [System.Net.Http.StringContent]::new($scrollBody, [System.Text.Encoding]::UTF8, "application/json")
      $contents.Add($content)
      $tasks.Add($client.PostAsync($stateUrl, $content))
    }
    foreach ($task in $tasks) {
      $scrollResponse = $task.GetAwaiter().GetResult()
      try {
        if ([int]$scrollResponse.StatusCode -ne 202) {
          throw "scroll state endpoint returned $([int]$scrollResponse.StatusCode), expected 202"
        }
      } finally {
        $scrollResponse.Dispose()
      }
    }
    Wait-RepoRows $dockWindow "win-ntf-scroll-smoke" 128

    $pattern = Get-ScrollablePattern $dockWindow
    $vertical = $pattern.Current.VerticallyScrollable
    if ($vertical) {
      $pattern.SetScrollPercent(-1, 60)
    } else {
      $pattern.SetScrollPercent(60, -1)
    }
    Start-Sleep -Milliseconds 150
    if ($vertical) { $before = $pattern.Current.VerticalScrollPercent }
    else { $before = $pattern.Current.HorizontalScrollPercent }
    if ($before -le 0) { throw "scroll position did not advance: $before" }

    foreach ($update in @(@{ seq = 2; state = "working" }, @{ seq = 3; state = "blocked" })) {
      $updateBody = @{ repo = "win-ntf-scroll-smoke"; sessionId = "scroll-0"; seq = $update.seq; app = "smoke"; state = $update.state } | ConvertTo-Json -Compress
      $updateResponse = Invoke-WebRequest -UseBasicParsing -Uri $stateUrl -Method Post -ContentType "application/json" -Body $updateBody -TimeoutSec 5
      if ($updateResponse.StatusCode -ne 202) {
        throw "scroll state $($update.state) endpoint returned $($updateResponse.StatusCode), expected 202"
      }
      Start-Sleep -Milliseconds 200
      $pattern = Get-ScrollablePattern $dockWindow
      if ($vertical) { $after = $pattern.Current.VerticalScrollPercent }
      else { $after = $pattern.Current.HorizontalScrollPercent }
      if ([Math]::Abs($after - $before) -gt 0.25) {
        throw "scroll position changed: before=$before after=$after"
      }
    }
    Write-Host "PASS scroll position survives heartbeat and state update"
  } finally {
    foreach ($content in $contents) { $content.Dispose() }
    if ($null -ne $client) { $client.Dispose() }
  }

  Write-Host "PASS startup edge bar, health, notify, independent session rows, close, scroll preservation and foreground smoke test."
} finally {
  if (-not $process.HasExited) {
    try { $process.CloseMainWindow() | Out-Null } catch { }
    Start-Sleep -Seconds 2
    if (-not $process.HasExited) {
      Stop-Process -Id $process.Id -Force
      $process.WaitForExit(5000)
    }
  }

  if ($RemoveTempDir) {
    $resolvedExe = Resolve-Path $ExePath
    $candidate = Split-Path -Parent $resolvedExe
    if ((Split-Path -Leaf $candidate) -like "wnt-*") {
      Remove-Item $candidate -Recurse -Force
      Write-Host "Removed temp directory $candidate"
    }
  }
}
