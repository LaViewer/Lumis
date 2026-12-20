# Captures only the Lumis window (PrintWindow, works even if it is behind other windows) as PNG
param([string]$Out, [string]$Proc = 'Lumis', [int]$Width = 1600)
Add-Type -AssemblyName System.Drawing
if (-not ('WinCap' -as [type])) {
Add-Type -ReferencedAssemblies System.Drawing @'
using System; using System.Drawing; using System.Runtime.InteropServices;
public static class WinCap {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  public static Bitmap Grab(IntPtr h) {
    RECT r; GetWindowRect(h, out r);
    var bmp = new Bitmap(r.R - r.L, r.B - r.T);
    using (var g = Graphics.FromImage(bmp)) { var dc = g.GetHdc(); PrintWindow(h, dc, 2); g.ReleaseHdc(dc); }
    return bmp;
  }
}
'@ }
[void][WinCap]::SetProcessDPIAware()
$p = Get-Process $Proc -ErrorAction Stop | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
$bmp = [WinCap]::Grab($p.MainWindowHandle)
if ($bmp.Width -gt $Width) { $h = [int]($bmp.Height * $Width / $bmp.Width); $s = New-Object System.Drawing.Bitmap $bmp, $Width, $h; $bmp.Dispose(); $bmp = $s }
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
"ok $Out"
