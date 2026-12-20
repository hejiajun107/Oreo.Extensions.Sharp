#requires -Version 5.1
<#
Round 62 ui-input-r62 - Win32 P/Invoke helper for targeted, per-window message input.

Scope and safety contract
------------------------
* This helper ONLY posts (or, when explicitly asked, sends with a timeout) window
  messages to one HWND that the caller discovered for the client process it
  spawned itself.  It never enumerates or targets any other process's window.
* It does NOT call SendInput, keybd_event, mouse_event, SetCursorPos,
  SetForegroundWindow, SetActiveWindow, SetFocus, SetWindowPos, ShowWindow or
  any other input/activation API.  Nothing here moves the physical pointer,
  changes keyboard focus, raises a window or injects global desktop input.
* Read-only Win32 calls (EnumWindows, GetClientRect, GetWindowRect,
  ClientToScreen, GetForegroundWindow, GetCursorPos, GetWindowLongPtrW,
  IsWindowVisible, MapVirtualKeyW) are used only to locate the client's own
  window and to record evidence that the foreground window and the physical
  cursor stayed where they were.
* The client's own winit window procedure handles the posted messages.  On
  WM_LBUTTONDOWN winit itself calls SetCapture(hwnd) and on WM_LBUTTONUP it
  calls ReleaseCapture(); that is the client's reaction to the message, not
  input generated here.  Callers should keep down/up close together.

Messages supported (all values from the public Win32 headers):
  WM_MOUSEMOVE 0x0200, WM_LBUTTONDOWN 0x0201, WM_LBUTTONUP 0x0202,
  WM_LBUTTONDBLCLK 0x0203, WM_RBUTTONDOWN 0x0204, WM_RBUTTONUP 0x0205,
  WM_MBUTTONDOWN 0x0207, WM_MBUTTONUP 0x0208,
  WM_KEYDOWN 0x0100, WM_KEYUP 0x0101, WM_CHAR 0x0102.

Dot-source this file, then call the VeraOs* functions.  Every function returns
plain PowerShell objects so callers can serialize them as evidence.
#>

if (-not ('VeraUiOsInput.Native' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace VeraUiOsInput
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    public sealed class WindowInfo
    {
        public long Handle;
        public int ProcessId;
        public string Title = "";
        public string ClassName = "";
        public bool Visible;
        public int ClientWidth;
        public int ClientHeight;
        public int WindowLeft;
        public int WindowTop;
        public int WindowWidth;
        public int WindowHeight;
        public int ClientOriginX;
        public int ClientOriginY;
        public long Style;
        public long ExStyle;
    }

    public sealed class PostResult
    {
        public bool Ok;
        public int Win32Error;
        public string MessageName = "";
        public long Handle;
        public uint Message;
        public long WParam;
        public long LParam;
        public int LParamLow;
        public int LParamHigh;
        public string Mode = "PostMessageW";
    }

    public static class Native
    {
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowTextW(IntPtr hWnd, StringBuilder text, int maxCount);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassNameW(IntPtr hWnd, StringBuilder text, int maxCount);
        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")]
        public static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        public static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int index);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        public static extern int GetWindowLong32(IntPtr hWnd, int index);
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll")]
        public static extern uint MapVirtualKeyW(uint code, uint mapType);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessageTimeoutW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam,
            uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")]
        public static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);

        public static WindowInfo[] EnumProcessWindows(uint pid)
        {
            List<WindowInfo> found = new List<WindowInfo>();
            EnumWindows(delegate (IntPtr hWnd, IntPtr lParam)
            {
                uint owner;
                GetWindowThreadProcessId(hWnd, out owner);
                if (owner != pid) return true;
                found.Add(Describe(hWnd, (int)owner));
                return true;
            }, IntPtr.Zero);
            return found.ToArray();
        }

        public static WindowInfo Describe(IntPtr hWnd, int pid)
        {
            WindowInfo w = new WindowInfo();
            w.Handle = hWnd.ToInt64();
            w.ProcessId = pid;
            StringBuilder title = new StringBuilder(512);
            GetWindowTextW(hWnd, title, title.Capacity);
            w.Title = title.ToString();
            StringBuilder cls = new StringBuilder(256);
            GetClassNameW(hWnd, cls, cls.Capacity);
            w.ClassName = cls.ToString();
            w.Visible = IsWindowVisible(hWnd);
            RECT cr;
            if (GetClientRect(hWnd, out cr))
            {
                w.ClientWidth = cr.Right - cr.Left;
                w.ClientHeight = cr.Bottom - cr.Top;
            }
            RECT wr;
            if (GetWindowRect(hWnd, out wr))
            {
                w.WindowLeft = wr.Left;
                w.WindowTop = wr.Top;
                w.WindowWidth = wr.Right - wr.Left;
                w.WindowHeight = wr.Bottom - wr.Top;
            }
            POINT origin = new POINT();
            if (ClientToScreen(hWnd, ref origin))
            {
                w.ClientOriginX = origin.X;
                w.ClientOriginY = origin.Y;
            }
            w.Style = GetWindowLongPtr(hWnd, -16);
            w.ExStyle = GetWindowLongPtr(hWnd, -20);
            return w;
        }

        public static long GetWindowLongPtr(IntPtr hWnd, int index)
        {
            if (IntPtr.Size == 8) return GetWindowLongPtr64(hWnd, index).ToInt64();
            return GetWindowLong32(hWnd, index);
        }

        public static WindowInfo DescribeByHandle(long handle)
        {
            IntPtr h = new IntPtr(handle);
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            return Describe(h, (int)pid);
        }

        public static long ForegroundHandle() { return GetForegroundWindow().ToInt64(); }
        public static int[] CursorPosition()
        {
            POINT p;
            GetCursorPos(out p);
            return new int[] { p.X, p.Y };
        }

        // WM_NULL round trip with SMTO_ABORTIFHUNG | SMTO_BLOCK (0x0002 | 0x0001):
        // only used as a diagnostic that the client's message pump is responsive.
        public static PostResult SendNullTimeout(long handle, uint timeoutMs)
        {
            PostResult r = new PostResult();
            r.Handle = handle;
            r.Message = 0;
            r.MessageName = "WM_NULL";
            r.Mode = "SendMessageTimeoutW";
            IntPtr result;
            IntPtr ok = SendMessageTimeoutW(new IntPtr(handle), 0, IntPtr.Zero, IntPtr.Zero,
                0x0002 | 0x0001, timeoutMs, out result);
            if (ok == IntPtr.Zero) r.Win32Error = Marshal.GetLastWin32Error();
            r.Ok = ok != IntPtr.Zero;
            return r;
        }

        public static PostResult Post(long handle, uint msg, long wparam, long lparam, string name)
        {
            PostResult r = new PostResult();
            r.Handle = handle;
            r.Message = msg;
            r.MessageName = name;
            r.WParam = wparam;
            r.LParam = lparam;
            r.Mode = "PostMessageW";
            uint bits = unchecked((uint)lparam);
            r.LParamLow = unchecked((short)(bits & 0xFFFF));
            r.LParamHigh = unchecked((short)((bits >> 16) & 0xFFFF));
            bool ok = PostMessageW(new IntPtr(handle), msg, new IntPtr(wparam), new IntPtr(lparam));
            if (!ok) r.Win32Error = Marshal.GetLastWin32Error();
            r.Ok = ok;
            return r;
        }
    }
}
'@
}

# ---------------------------------------------------------------------------
# Read-only discovery / evidence helpers
# ---------------------------------------------------------------------------

function Get-VeraOsTopLevelWindows {
    param([Parameter(Mandatory = $true)][int]$ProcessId)
    $list = [VeraUiOsInput.Native]::EnumProcessWindows([uint32]$ProcessId)
    $out = @()
    foreach ($w in $list) {
        $out += [pscustomobject][ordered]@{
            handle          = ('0x{0:X}' -f $w.Handle)
            handleValue     = $w.Handle
            processId       = $w.ProcessId
            title           = $w.Title
            className       = $w.ClassName
            visible         = $w.Visible
            clientWidth     = $w.ClientWidth
            clientHeight    = $w.ClientHeight
            clientOriginX   = $w.ClientOriginX
            clientOriginY   = $w.ClientOriginY
            windowLeft      = $w.WindowLeft
            windowTop       = $w.WindowTop
            windowWidth     = $w.WindowWidth
            windowHeight    = $w.WindowHeight
            style           = ('0x{0:X}' -f $w.Style)
            exStyle         = ('0x{0:X}' -f $w.ExStyle)
        }
    }
    return $out
}

function Get-VeraOsWindowInfo {
    param([Parameter(Mandatory = $true)][long]$Handle)
    $w = [VeraUiOsInput.Native]::DescribeByHandle($Handle)
    return [pscustomobject][ordered]@{
        handle          = ('0x{0:X}' -f $w.Handle)
        handleValue     = $w.Handle
        processId       = $w.ProcessId
        title           = $w.Title
        className       = $w.ClassName
        visible         = $w.Visible
        clientWidth     = $w.ClientWidth
        clientHeight    = $w.ClientHeight
        clientOriginX   = $w.ClientOriginX
        clientOriginY   = $w.ClientOriginY
        windowLeft      = $w.WindowLeft
        windowTop       = $w.WindowTop
        windowWidth     = $w.WindowWidth
        windowHeight    = $w.WindowHeight
        style           = ('0x{0:X}' -f $w.Style)
        exStyle         = ('0x{0:X}' -f $w.ExStyle)
    }
}

# The client's tracing log writer keeps ra2.log open without read sharing, so
# evidence readers must open it with FileShare.ReadWrite | Delete.  Returns
# $null while the file does not exist yet; a read racing a write is retried.
function Read-VeraOsSharedText {
    param([Parameter(Mandatory = $true)][string]$Path)
    $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
    for ($attempt = 0; $attempt -lt 8; $attempt++) {
        $stream = $null
        $reader = $null
        try {
            $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, $share)
            $reader = New-Object System.IO.StreamReader($stream)
            return $reader.ReadToEnd()
        } catch [System.IO.IOException] {
            Start-Sleep -Milliseconds 15
        } catch [System.UnauthorizedAccessException] {
            Start-Sleep -Milliseconds 15
        } finally {
            if ($null -ne $reader) { $reader.Dispose() }
            elseif ($null -ne $stream) { $stream.Dispose() }
        }
    }
    return $null
}

# Read only complete lines (text up to the last newline) so a half-flushed
# tracing line is never mistaken for a full trace record.
function Read-VeraOsSharedLogLines {
    param([Parameter(Mandatory = $true)][string]$Path)
    $text = Read-VeraOsSharedText -Path $Path
    if ($null -eq $text) { return @() }
    $last = $text.LastIndexOf("`n")
    if ($last -lt 0) { return @() }
    return @($text.Substring(0, $last) -split "`n" | ForEach-Object { $_.TrimEnd("`r") })
}

# Locate the client's own top-level window by PID.  The -SPAWN hidden window is
# not visible, so visibility is recorded, never required.  When several
# top-level windows belong to the PID, the one with the largest client area is
# chosen (the game window); every window seen is returned in -All for evidence.
function Find-VeraOsClientWindow {
    param(
        [Parameter(Mandatory = $true)][int]$ProcessId,
        [string]$TitleMatch = '',
        [switch]$All
    )
    $windows = @(Get-VeraOsTopLevelWindows -ProcessId $ProcessId)
    $candidates = @($windows | Where-Object { $_.clientWidth -gt 0 -and $_.clientHeight -gt 0 })
    if ($TitleMatch -ne '') {
        $candidates = @($candidates | Where-Object { $_.title -like $TitleMatch })
    }
    if ($candidates.Count -eq 0) {
        if ($All) { return [pscustomobject]@{ window = $null; all = $windows } }
        return $null
    }
    $best = $candidates | Sort-Object -Property @{ Expression = { $_.clientWidth * $_.clientHeight }; Descending = $true } | Select-Object -First 1
    if ($All) { return [pscustomobject]@{ window = $best; all = $windows } }
    return $best
}

function Get-VeraOsPointerState {
    $fg = [VeraUiOsInput.Native]::ForegroundHandle()
    $cur = [VeraUiOsInput.Native]::CursorPosition()
    return [pscustomobject][ordered]@{
        foregroundHandle = ('0x{0:X}' -f $fg)
        foregroundValue  = $fg
        cursorX          = $cur[0]
        cursorY          = $cur[1]
    }
}

# ---------------------------------------------------------------------------
# Message construction and posting
# ---------------------------------------------------------------------------

$script:VeraOsMsg = @{
    WM_MOUSEMOVE     = 0x0200
    WM_LBUTTONDOWN   = 0x0201
    WM_LBUTTONUP     = 0x0202
    WM_LBUTTONDBLCLK = 0x0203
    WM_RBUTTONDOWN   = 0x0204
    WM_RBUTTONUP     = 0x0205
    WM_MBUTTONDOWN   = 0x0207
    WM_MBUTTONUP     = 0x0208
    WM_KEYDOWN       = 0x0100
    WM_KEYUP         = 0x0101
    WM_CHAR          = 0x0102
}

# Mouse key-state bits carried in wParam of mouse messages.
$script:VeraOsMouseKeys = @{
    None     = 0x0000
    Left     = 0x0001   # MK_LBUTTON
    Right    = 0x0002   # MK_RBUTTON
    Shift    = 0x0004   # MK_SHIFT
    Control  = 0x0008   # MK_CONTROL
    Middle   = 0x0010   # MK_MBUTTON
}

# Virtual-key codes (public Win32 constants).
$script:VeraOsVk = @{
    Shift    = 0x10
    Control  = 0x11
    Menu     = 0x12
    Escape   = 0x1B
    Return   = 0x0D
    Tab      = 0x09
    Space    = 0x20
    LShift   = 0xA0
    RShift   = 0xA1
    LControl = 0xA2
    RControl = 0xA3
    F10      = 0x79
    P        = 0x50
}

function Get-VeraOsScanCode {
    param([Parameter(Mandatory = $true)][int]$VirtualKey)
    # MAPVK_VK_TO_VSC = 0: scan code used on this machine's current layout.
    return [int]([VeraUiOsInput.Native]::MapVirtualKeyW([uint32]$VirtualKey, 0) -band 0xFF)
}

function New-VeraOsMouseLParam {
    param([Parameter(Mandatory = $true)][int]$X, [Parameter(Mandatory = $true)][int]$Y)
    if ($X -lt -32768 -or $X -gt 32767 -or $Y -lt -32768 -or $Y -gt 32767) {
        throw "mouse coordinate outside the 16-bit signed lParam range: ($X,$Y)"
    }
    $bits = ((([uint32]$Y) -band 0xFFFF) -shl 16) -bor (([uint32]$X) -band 0xFFFF)
    return ConvertTo-VeraOsSigned32 -Bits ([uint32]$bits)
}

# A 32-bit message parameter travels in a 64-bit LPARAM: sign-extend it the
# way MAKELPARAM / Windows does, so post-update key flags (bit 31) fit IntPtr.
function ConvertTo-VeraOsSigned32 {
    param([Parameter(Mandatory = $true)][uint32]$Bits)
    if (($Bits -band 0x80000000) -ne 0) { return [long]([int64]$Bits - [int64]4294967296) }
    return [long]$Bits
}

function New-VeraOsMouseWParam {
    param([string]$Buttons = 'None')
    $value = 0
    foreach ($part in ($Buttons -split '[,|+\s]+' | Where-Object { $_ -ne '' })) {
        if (-not $script:VeraOsMouseKeys.ContainsKey($part)) { throw "unknown mouse key-state name '$part'" }
        $value = $value -bor [int]$script:VeraOsMouseKeys[$part]
    }
    return [long]$value
}

function New-VeraOsKeyLParam {
    param(
        [Parameter(Mandatory = $true)][int]$ScanCode,
        [switch]$Extended,
        [switch]$Up
    )
    [uint32]$bits = 1                                    # repeat count 1
    $bits = $bits -bor (([uint32]($ScanCode -band 0xFF)) -shl 16)
    if ($Extended) { $bits = $bits -bor (1 -shl 24) }
    if ($Up) { $bits = $bits -bor (1 -shl 30) -bor (1 -shl 31) }  # previous state down, transition
    return ConvertTo-VeraOsSigned32 -Bits ([uint32]$bits)
}

# Low-level: PostMessageW to exactly this HWND.  Returns the PostResult as a
# plain object (also records the Win32 error if the post was refused).
function Invoke-VeraOsPost {
    param(
        [Parameter(Mandatory = $true)][long]$Handle,
        [Parameter(Mandatory = $true)][uint32]$Message,
        [long]$WParam = 0,
        [long]$LParam = 0,
        [string]$Name = ''
    )
    if ($Name -eq '') { $Name = ('0x{0:X4}' -f $Message) }
    $r = [VeraUiOsInput.Native]::Post($Handle, $Message, $WParam, $LParam, $Name)
    return [pscustomobject][ordered]@{
        ok         = $r.Ok
        win32Error = $r.Win32Error
        mode       = $r.Mode
        message    = ('0x{0:X4}' -f $r.Message)
        messageName = $r.MessageName
        handle     = ('0x{0:X}' -f $r.Handle)
        wParam     = ('0x{0:X}' -f $r.WParam)
        lParam     = ('0x{0:X}' -f $r.LParam)
        lParamLow  = $r.LParamLow
        lParamHigh = $r.LParamHigh
    }
}

# Diagnostic only: WM_NULL with a timeout, proving the target pump dispatches.
function Test-VeraOsPumpResponsive {
    param([Parameter(Mandatory = $true)][long]$Handle, [uint32]$TimeoutMs = 2000)
    $r = [VeraUiOsInput.Native]::SendNullTimeout($Handle, $TimeoutMs)
    return [pscustomobject][ordered]@{
        ok         = $r.Ok
        win32Error = $r.Win32Error
        mode       = $r.Mode
        messageName = 'WM_NULL'
        handle     = ('0x{0:X}' -f $r.Handle)
    }
}

function Send-VeraOsMouseMessage {
    param(
        [Parameter(Mandatory = $true)][long]$Handle,
        [Parameter(Mandatory = $true)][ValidateSet('Move', 'LeftDown', 'LeftUp', 'LeftDblClk', 'RightDown', 'RightUp', 'MiddleDown', 'MiddleUp')][string]$Action,
        [Parameter(Mandatory = $true)][int]$X,
        [Parameter(Mandatory = $true)][int]$Y,
        [string]$Buttons = 'None'
    )
    $msg = switch ($Action) {
        'Move'        { 0x0200 }
        'LeftDown'    { 0x0201 }
        'LeftUp'      { 0x0202 }
        'LeftDblClk'  { 0x0203 }
        'RightDown'   { 0x0204 }
        'RightUp'     { 0x0205 }
        'MiddleDown'  { 0x0207 }
        'MiddleUp'    { 0x0208 }
    }
    $names = @{ 0x0200 = 'WM_MOUSEMOVE'; 0x0201 = 'WM_LBUTTONDOWN'; 0x0202 = 'WM_LBUTTONUP'; 0x0203 = 'WM_LBUTTONDBLCLK'; 0x0204 = 'WM_RBUTTONDOWN'; 0x0205 = 'WM_RBUTTONUP'; 0x0207 = 'WM_MBUTTONDOWN'; 0x0208 = 'WM_MBUTTONUP' }
    $wparam = New-VeraOsMouseWParam -Buttons $Buttons
    $lparam = New-VeraOsMouseLParam -X $X -Y $Y
    return Invoke-VeraOsPost -Handle $Handle -Message ([uint32]$msg) -WParam $wparam -LParam $lparam -Name $names[$msg]
}

function Send-VeraOsKeyMessage {
    param(
        [Parameter(Mandatory = $true)][long]$Handle,
        [Parameter(Mandatory = $true)][int]$VirtualKey,
        [ValidateSet('Down', 'Up')][string]$Action = 'Down',
        [int]$ScanCode = -1,
        [switch]$Extended
    )
    if ($ScanCode -lt 0) { $ScanCode = Get-VeraOsScanCode -VirtualKey $VirtualKey }
    $up = ($Action -eq 'Up')
    $wparam = [long]$VirtualKey
    $lparam = New-VeraOsKeyLParam -ScanCode $ScanCode -Extended:$Extended -Up:$up
    $name = if ($up) { 'WM_KEYUP' } else { 'WM_KEYDOWN' }
    $msg = if ($up) { 0x0101 } else { 0x0100 }
    return Invoke-VeraOsPost -Handle $Handle -Message ([uint32]$msg) -WParam $wparam -LParam $lparam -Name $name
}

function Send-VeraOsCharMessage {
    param([Parameter(Mandatory = $true)][long]$Handle, [Parameter(Mandatory = $true)][int]$CharacterCode)
    $lparam = New-VeraOsKeyLParam -ScanCode 0
    return Invoke-VeraOsPost -Handle $Handle -Message ([uint32]0x0102) -WParam ([long]$CharacterCode) -LParam $lparam -Name 'WM_CHAR'
}
