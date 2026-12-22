param([Parameter(Mandatory)][string]$OutPath)
& (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) "Focus.ps1") | Out-Null
$proc = Get-Process KingdomTwoCrowns -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $proc) { Write-Error "game not running"; exit 1 }
$code = @"
using System; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices; using System.Text;
public class WCap {
  delegate bool EP(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EP p, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
  public static IntPtr Unity(uint pid) {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h,l)=>{ uint p; GetWindowThreadProcessId(h,out p);
      if(p==pid){ var sb=new StringBuilder(256); GetClassName(h,sb,256);
        if(sb.ToString()=="UnityWndClass"){found=h;return false;}} return true;}, IntPtr.Zero);
    return found;
  }
  public static void Save(IntPtr hwnd, string path) {
    RECT cr; GetClientRect(hwnd, out cr); int w=cr.R-cr.L, h=cr.B-cr.T;
    using(var bmp=new Bitmap(w,h)){
      using(var g=Graphics.FromImage(bmp)){ var hdc=g.GetHdc(); PrintWindow(hwnd,hdc,2); g.ReleaseHdc(hdc); }
      var d=System.IO.Path.GetDirectoryName(path); if(d!=null) System.IO.Directory.CreateDirectory(d);
      bmp.Save(path, ImageFormat.Png);
    }
  }
}
"@
Add-Type -TypeDefinition $code -ReferencedAssemblies System.Drawing
$hwnd = [WCap]::Unity([uint32]$proc.Id)
if ($hwnd -eq [IntPtr]::Zero) { Write-Error "UnityWndClass not found"; exit 1 }
Start-Sleep -Milliseconds 800
[WCap]::Save($hwnd, $OutPath)
Write-Output $OutPath