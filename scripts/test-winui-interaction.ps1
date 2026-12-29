# Run with Windows PowerShell on an interactive desktop.
param(
    [Parameter(Mandatory)][string]$AppPath,
    [switch]$CardsOnly,
    [switch]$WindowOnly,
    [switch]$TestPinyin,
    [ValidateRange(280,420)][int]$WindowWidth = 350,
    [ValidateRange(11,20)][int]$FontSize = 14
)
$ErrorActionPreference = 'Stop'
if ($TestPinyin -and !$CardsOnly) { throw 'Use -TestPinyin with -CardsOnly' }
if ($WindowOnly -and $CardsOnly) { throw 'Choose one test suite' }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase, System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class FloatTodoUiTest {
    public struct Point { public int X, Y; public Point(int x, int y) { X=x; Y=y; } }
    private delegate bool EnumProc(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr data);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder title, int n);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint="GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hwnd,int index);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, int data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    public static uint Owner(IntPtr hwnd) { uint id; GetWindowThreadProcessId(hwnd, out id); return id; }
    public static IntPtr MainWindow(int pid) {
        IntPtr result=IntPtr.Zero;
        EnumWindows((w,d) => {
            if(Owner(w)!=pid) return true;
            var title=new StringBuilder(128); GetWindowText(w,title,title.Capacity);
            if(title.ToString()!="FloatTodo") return true;
            result=w; return false;
        }, IntPtr.Zero);
        return result;
    }
}
'@
[void][FloatTodoUiTest]::SetThreadDpiAwarenessContext([IntPtr](-4))
$scope = [Windows.Automation.TreeScope]::Descendants
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('FloatTodo-UI-' + [Guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $fixture)
$settings = @{
    Language='en-US'; GlobalShortcut='Ctrl+Alt+Shift+6'; Window=@{ Left=240; Top=140; Width=350; Height=540; Topmost=$true; AutoHide=$false }
    Update=@{ AutoCheckUpdate=$false; AutoDownloadUpdate=$false; InstallOnExit=$false }
    FeatureGuide=@{ SeenFeatureIds=@('new-memo-v1','archive-tabs-v1','desktop-preview-v1') }
}
if ($WindowOnly) { $settings.Window.Topmost = $false }
if ($CardsOnly) {
    $settings.Appearance = @{ FontSize=$FontSize }
    $settings.Window.Width = $WindowWidth
    $settings.Window.Height = 660
}
$settings | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $fixture 'settings.json') -Encoding UTF8
$file = Join-Path $fixture 'todos.json'
$note = (1..9 | ForEach-Object { 'Line {0:D2} sample text for accurate caret placement.' -f $_ }) -join [char]10
# Cover layout after a hyperlink, CJK glyphs and a supplementary Unicode character.
$unicode = [char]::ConvertFromUtf32(0x1f4cc) + [char]0x8bb0 + [char]0x4e8b
$note = $note.Replace('Line 02 sample text for accurate caret placement.', "$unicode https://example.invalid/notes")
if ($CardsOnly) {
    $han = [string][char]0x4e2d
    $note = "Line 01`r`n$han https://x.io $han`n`r$unicode AB`nLast`n" + ($han * 43)
    $normalized = $note.Replace("`r`n","`n").Replace("`r","`n")
}
$memos = @(@{ Id=[Guid]::NewGuid(); Order=0; Text=$note },@{ Id=[Guid]::NewGuid(); Order=1; Text='Second note' },@{ Id=[Guid]::NewGuid(); Order=2; Text='Filed note'; IsArchived=$true; IsCompleted=$true })
if ($CardsOnly) {
    $memos += 3..65 | ForEach-Object { @{ Id=[Guid]::NewGuid(); Order=$_; Text="Scroll $_" } }
}
@{Version=3;Memos=$memos} |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $file -Encoding UTF8

function Require($condition, [string]$message) { if (!$condition) { throw $message } }
function WaitFor([scriptblock]$read) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do { $value = & $read; if ($value) { return $value }; Start-Sleep -Milliseconds 50 } while ($timer.Elapsed.TotalSeconds -lt 6)
    throw "Timed out waiting for $read at $($MyInvocation.ScriptLineNumber)"
}
function VisibleControl($property, $value) {
    $condition = New-Object Windows.Automation.PropertyCondition($property, $value)
    foreach ($element in $root.FindAll($scope, $condition)) { if (!$element.Current.IsOffscreen) { return $element } }
}
function ById([string]$id) { VisibleControl ([Windows.Automation.AutomationElement]::AutomationIdProperty) $id }
function ByName([string]$name) { VisibleControl ([Windows.Automation.AutomationElement]::NameProperty) $name }
function CardText([string]$name) {
    $condition = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::AutomationIdProperty,'DisplayText')
    foreach ($element in $root.FindAll($scope, $condition)) {
        if (!$element.Current.IsOffscreen -and $element.Current.Name.Trim() -eq $name) { return $element }
    }
}
function ClickAt([int]$x, [int]$y, [switch]$right) {
    $pt = New-Object FloatTodoUiTest+Point($x,$y)
    Require ([FloatTodoUiTest]::Owner([FloatTodoUiTest]::WindowFromPoint($pt)) -eq $process.Id) 'The test window is covered'
    MoveMouse $x $y
    Start-Sleep -Milliseconds 95
    $actualPoint = New-Object FloatTodoUiTest+Point
    [void][FloatTodoUiTest]::GetCursorPos([ref]$actualPoint)
    Require ([Math]::Abs($actualPoint.X-$x) -le 1 -and [Math]::Abs($actualPoint.Y-$y) -le 1) 'Cursor moved outside the test target'
    Require ([FloatTodoUiTest]::Owner([FloatTodoUiTest]::WindowFromPoint($pt)) -eq $process.Id) 'The test lost its input target'
    if ($right) { $down=8; $up=16 } else { $down=2; $up=4 }
    [FloatTodoUiTest]::mouse_event($down,0,0,0,[UIntPtr]::Zero)
    try { Start-Sleep -Milliseconds 80 }
    finally { [FloatTodoUiTest]::mouse_event($up,0,0,0,[UIntPtr]::Zero) }
}
function MoveMouse([int]$x, [int]$y) {
    $screen = [Windows.Forms.SystemInformation]::VirtualScreen
    $nx = [int](($x-$screen.Left)*65535/($screen.Width-1))
    $ny = [int](($y-$screen.Top)*65535/($screen.Height-1))
    # Send real movement packets during a drag so the native text control receives updates.
    [FloatTodoUiTest]::mouse_event(0xc001,$nx,$ny,0,[UIntPtr]::Zero)
}
function Click($element) {
    Require ($element -and !$element.Current.BoundingRectangle.IsEmpty) 'Missing click target'
    # A flyout can expose a menu item before its opening animation finishes.
    if ($element.Current.ControlType -eq [Windows.Automation.ControlType]::MenuItem) {
        $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        return
    }
    $r = $element.Current.BoundingRectangle
    ClickAt ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2))
}
function Keys([string]$keys) {
    Require ([FloatTodoUiTest]::Owner([FloatTodoUiTest]::GetForegroundWindow()) -eq $process.Id) 'Keyboard focus moved outside the test'
    [Windows.Forms.SendKeys]::SendWait($keys)
    Start-Sleep -Milliseconds 200
}
function ValueOf($editor) { $editor.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern) }
function Offset($text, $range) {
    $prefix = $text.DocumentRange.Clone()
    $prefix.MoveEndpointByRange([Windows.Automation.Text.TextPatternRangeEndpoint]::End, $range, [Windows.Automation.Text.TextPatternRangeEndpoint]::Start)
    $prefix.GetText(-1).Length
}
function CloseFixture { [void][FloatTodoUiTest]::PostMessage($hwnd,0x10,[IntPtr]::Zero,[IntPtr]::Zero) }

# Use actual preview glyph rectangles, before the toolbar or focus can move the list.
# UIA Character counts the emoji once, while TextBox offsets count both UTF-16 units.
function GlyphRect([int]$index) {
    $previewText = (ById 'DisplayText').GetCurrentPattern([Windows.Automation.TextPattern]::Pattern)
    $range = $previewText.DocumentRange.Clone()
    $units = [Globalization.StringInfo]::ParseCombiningCharacters($normalized.Substring(0,$index)).Length
    [void]$range.MoveEndpointByUnit('Start','Character',$units)
    $range.MoveEndpointByRange('End',$range,'Start')
    [void]$range.MoveEndpointByUnit('End','Character',1)
    Require ($range.GetText(-1) -ceq [Globalization.StringInfo]::GetNextTextElement($normalized,$index)) "Unexpected preview glyph at $index"
    $rect = $range.GetBoundingRectangles()[0]
    Require ($rect -and !$rect.IsEmpty) "Glyph at $index is not visible"
    $rect
}
function CheckCaret([string]$label, [int]$x, [int]$y, [int]$expected, [switch]$keep) {
    ClickAt $x $y
    $box = WaitFor { $e=ById 'BodyEditor'; if ($e -and $e.Current.HasKeyboardFocus) { $e } }
    Start-Sleep -Milliseconds 100
    $text = $box.GetCurrentPattern([Windows.Automation.TextPattern]::Pattern)
    $selection = $text.GetSelection()[0]
    $actual = Offset $text $selection
    Require ($actual -eq $expected -and !$selection.GetText(-1)) "$label at ($x,$y) expected $expected, selected $actual"
    if (!$keep) { Keys '{ESC}' }
}
function CheckGlyph([string]$label, [int]$index, [switch]$trailing) {
    $g = GlyphRect $index
    $x = if ($trailing) { $g.Right-2 } else { $g.Left+2 }
    $expected = if ($trailing) { $index + [Globalization.StringInfo]::GetNextTextElement($normalized,$index).Length } else { $index }
    CheckCaret $label $x ($g.Top+$g.Height/2) $expected
}
function CheckPinyin([int]$index) {
    $g = GlyphRect $index
    CheckCaret 'IME entry' ($g.Right-2) ($g.Top+$g.Height/2) ($index+2) -keep
    $box = ById 'BodyEditor'
    $text = $box.GetCurrentPattern([Windows.Automation.TextPattern]::Pattern)
    $expected = $text.DocumentRange.GetText(-1).Insert($index+2,([string][char]0x4f60+[char]0x597d))
    # Virtual keys for nihao + Space, with the user's active Pinyin IME. No layout changes.
    foreach ($key in 78,73,72,65,79,32) {
        Require ($box.Current.HasKeyboardFocus -and [FloatTodoUiTest]::GetForegroundWindow() -eq $hwnd) 'Lost IME focus'
        [FloatTodoUiTest]::keybd_event($key,0,0,[UIntPtr]::Zero)
        [FloatTodoUiTest]::keybd_event($key,0,2,[UIntPtr]::Zero)
        Start-Sleep -Milliseconds 150
    }
    [void](WaitFor { $text.DocumentRange.GetText(-1) -ceq $expected })
    Keys '{ESC}'
    'PASS: Pinyin composition committed after the emoji.'
}
function CheckScrolledCard($scroll) {
    $first = GlyphRect 0
    $normalized = (0..99 | ForEach-Object { 'Row {0:D3}' -f $_ }) -join [char]10
    ClickAt ($first.Left+1) ($first.Top+$first.Height/2)
    (ValueOf (WaitFor { ById 'BodyEditor' })).SetValue($normalized)
    Keys '{ESC}'
    $scroll.SetScrollPercent(-1,12)
    Start-Sleep -Milliseconds 500
    $preview = ById 'DisplayText'
    $r = $preview.Current.BoundingRectangle
    $tp = $preview.GetCurrentPattern([Windows.Automation.TextPattern]::Pattern)
    $hit = $tp.RangeFromPoint([Windows.Point]::new(($r.Left+2),($r.Top+$r.Height*.4)))
    $row = [Math]::Floor((Offset $tp $hit)/8)
    Require ($row -gt 0 -and $row -lt 100) 'Long card did not scroll'
    $index = [int]($row*8)
    $g = GlyphRect $index
    CheckCaret 'scrolled paragraph' ($g.Left+1) ($g.Top+$g.Height/2) $index -keep
    Start-Sleep -Milliseconds 350
    $text = (ById 'BodyEditor').GetCurrentPattern([Windows.Automation.TextPattern]::Pattern)
    $rect = $text.DocumentRange.FindText($normalized.Substring($index,7),$false,$false).GetBoundingRectangles()[0]
    Require ($rect -and [Math]::Abs($rect.Top-$g.Top) -lt $g.Height/2) "Row $row moved from $g to $rect"
    Write-Host "PASS: scrolled row $row, vertical movement $($rect.Top-$g.Top) px."
}
function TestCards {
    $full = (ById 'DisplayText').Current.BoundingRectangle
    $dpi = [FloatTodoUiTest]::GetDpiForWindow($hwnd)
    Write-Host "Testing cards at $dpi DPI, width $WindowWidth, font $FontSize, preview $full"
    Require (!(ById 'ExpandButton')) 'Unexpected fold control'
    Require ((ByName 'https://x.io').Current.ControlType -eq [Windows.Automation.ControlType]::Hyperlink) 'Preview link missing'
    $first = GlyphRect 0
    $before = $normalized.IndexOf($han)
    $after = $normalized.IndexOf($han,$before+1)
    $emoji = $normalized.IndexOf($unicode)
    $wrap = $normalized.LastIndexOf("`n")+1
    $last = GlyphRect ($normalized.Length-1)
    Require ($last.Bottom -le $full.Bottom+2) 'Final wrapped line clipped'
    CheckCaret 'hard line end' ($full.Right-8) ($first.Top+$first.Height/2) 7
    CheckGlyph 'before link' $before -trailing
    CheckGlyph 'after link' $after
    CheckGlyph 'after link trailing' $after -trailing
    $linked = GlyphRect $after
    CheckCaret 'link line end' ($full.Right-8) ($linked.Top+$linked.Height/2) ($after+1)
    $pin = GlyphRect $emoji
    CheckCaret 'empty paragraph' ($full.Left+20) (($linked.Bottom+$pin.Top)/2) ($emoji-1)
    CheckGlyph 'emoji start' $emoji
    CheckGlyph 'emoji end' $emoji -trailing
    CheckGlyph 'CJK after emoji' ($emoji+2) -trailing
    CheckGlyph 'Latin after emoji' ($emoji+5)
    CheckGlyph 'after LF' $wrap
    $line = GlyphRect $wrap
    $next = $wrap+1
    while ($next -lt $normalized.Length -and (GlyphRect $next).Top -eq $line.Top) { $next++ }
    Require ($next -lt $normalized.Length) 'Fixture must wrap at least once'
    CheckGlyph 'before soft wrap' ($next-1) -trailing
    CheckGlyph 'after soft wrap' $next
    CheckGlyph 'final character' ($normalized.Length-1) -trailing
    $second = (CardText 'Second note').Current.BoundingRectangle
    CheckCaret 'switch to second' ($second.Left+1) ($second.Top+$second.Height/2) 0 -keep
    CheckGlyph 'switch back' $after
    $scroll = (ById 'CardsList').GetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern)
    $scroll.SetScrollPercent(-1,100)
    [void](WaitFor { CardText 'Scroll 65' })
    Require (!(ById 'ExpandButton')) 'Recycled short cards show an expansion button'
    $scroll.SetScrollPercent(-1,0)
    [void](WaitFor { (ById 'DisplayText').Current.Name.StartsWith('Line 01') })
    Start-Sleep -Milliseconds 300
    CheckGlyph 'recycled long card' $emoji -trailing
    'PASS: full text, switched and recycled cards, hard and soft breaks, links, CJK and emoji.'
    if ($TestPinyin) { CheckPinyin $emoji }
    CheckScrolledCard $scroll
}

function IsPinned { ([FloatTodoUiTest]::GetWindowLongPtr($hwnd,-20).ToInt64() -band 8) -ne 0 }
function CheckPin([bool]$expected) {
    [void](WaitFor { (IsPinned) -eq $expected })
    $pin = WaitFor { ByName 'Pin to Top' }
    $toggle = $pin.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
    Require (($toggle.Current.ToggleState -eq 'On') -eq $expected) 'Pin button disagrees with the actual window'
    # Let the 300ms settings debounce elapse before opening the replacement target.
    Start-Sleep -Milliseconds 400
    [void](WaitFor { ([IO.File]::ReadAllText((Join-Path $fixture 'settings.json')) | ConvertFrom-Json).Window.Topmost -eq $expected })
}
function TestWindow {
    CheckPin $false
    $bounds = $root.Current.BoundingRectangle
    $point = New-Object FloatTodoUiTest+Point(([int]($bounds.Left+80)),([int]($bounds.Top+150)))
    $other = New-Object Windows.Forms.Form
    $other.Text = 'FloatTodo overlap test'
    $other.StartPosition = 'Manual'
    $other.SetBounds($point.X-45,$point.Y-60,210,145)
    $other.ShowInTaskbar = $false
    try {
        foreach ($expected in $true,$false) {
            Click (ByName 'Pin to Top')
            CheckPin $expected
            $other.Show()
            $other.Activate()
            [Windows.Forms.Application]::DoEvents()
            [void][FloatTodoUiTest]::SetForegroundWindow($other.Handle)
            [void](WaitFor { [FloatTodoUiTest]::GetForegroundWindow() -eq $other.Handle })
            Start-Sleep -Milliseconds 300
            $expectedOwner = if ($expected) { $process.Id } else { $PID }
            Require ([FloatTodoUiTest]::Owner([FloatTodoUiTest]::WindowFromPoint($point)) -eq $expectedOwner) "Actual overlap disagrees with pin=$expected"
            $opposite = if ($expected) { -2 } else { -1 }
            Require ([FloatTodoUiTest]::SetWindowPos($hwnd,[IntPtr]$opposite,0,0,0,0,0x13)) 'Cannot perturb Z-order'
            Start-Sleep -Milliseconds 600
            Require ((IsPinned) -eq $expected) "Did not repair pin=$expected while inactive"
            Require ([FloatTodoUiTest]::GetForegroundWindow() -eq $other.Handle) 'Repair stole foreground focus'
            Require ([FloatTodoUiTest]::Owner([FloatTodoUiTest]::WindowFromPoint($point)) -eq $expectedOwner) "Background repair left wrong overlap for pin=$expected"
            $other.Hide()
            [Windows.Forms.Application]::DoEvents()
            CheckPin $expected
            Click (ByName 'Window actions')
            Click (WaitFor { ByName 'Enter Desktop Preview' })
            [void](WaitFor { ([FloatTodoUiTest]::GetWindowLongPtr($hwnd,-20).ToInt64() -band 0x28) -eq 0x28 })
            Start-Sleep -Milliseconds 350
            $scale = [FloatTodoUiTest]::GetDpiForWindow($hwnd)/96
            ClickAt ($bounds.Right-21*$scale) ($bounds.Top+18*$scale)
            [void](WaitFor { ByName 'Pin to Top' })
            CheckPin $expected
            Click (ByName 'Hide panel')
            [void](WaitFor { ![FloatTodoUiTest]::IsWindowVisible($hwnd) })
            $reopen = Start-Process -FilePath $process.Path -ArgumentList ('--data-dir "'+$fixture+'"') -PassThru
            Require ($reopen.WaitForExit(6000)) 'Second launch failed to signal the fixture'
            [void](WaitFor { [FloatTodoUiTest]::IsWindowVisible($hwnd) })
            CheckPin $expected
            "PASS: pin=$expected, overlap, background repair, preview, hide and reopen."
        }
    } finally { $other.Close(); $other.Dispose() }
}

$cursor = New-Object FloatTodoUiTest+Point
[void][FloatTodoUiTest]::GetCursorPos([ref]$cursor)
$process = Start-Process -FilePath (Resolve-Path -LiteralPath $AppPath).Path -ArgumentList ('--data-dir "'+$fixture+'"') -PassThru
try {
    $hwnd = WaitFor { $w=[FloatTodoUiTest]::MainWindow($process.Id); if ($w -ne [IntPtr]::Zero) { $w } }
    $root = [Windows.Automation.AutomationElement]::FromHandle($hwnd)
    $preview = WaitFor { $e=ById 'DisplayText'; if ($e -and $e.Current.Name.StartsWith('Line 01')) { $e } }
    Start-Sleep -Milliseconds 750
    if ($WindowOnly) {
        TestWindow
        $passed = $true
        return
    }
    if ($CardsOnly) {
        TestCards
        $passed = $true
        return
    }
    $r = $preview.Current.BoundingRectangle
    $x = [int]($r.X+$r.Width*.36); $y = [int]($r.Y+$r.Height*.44)
    ClickAt $x $y
    $box = WaitFor { ById 'BodyEditor' }
    $text = $box.GetCurrentPattern([Windows.Automation.TextPattern]::Pattern)
    $expected = Offset $text ($text.RangeFromPoint((New-Object Windows.Point($x,$y))))
    $actual = Offset $text ($text.GetSelection()[0])
    Require ($expected -gt 0 -and $actual -eq $expected) "First tap hit $expected but selected $actual"
    Click (ById 'MoreButton')
    [void](WaitFor { ById 'MoreArchive' })
    Keys '{ESC}'
    Require ((Offset $text ($text.GetSelection()[0])) -eq $actual) 'Dismissing More moved the caret'
    $word = $text.DocumentRange.FindText('Line 03 sample', $false, $false)
    $wordRect = $word.GetBoundingRectangles()[0]
    $dragX = [int]($wordRect.Left+2); $dragY = [int]($wordRect.Top+$wordRect.Height/2)
    $dragWidth = [int]($wordRect.Width-4)
    $endPt = New-Object FloatTodoUiTest+Point(($dragX+$dragWidth),$dragY)
    Require ($dragWidth -gt 10 -and [FloatTodoUiTest]::Owner([FloatTodoUiTest]::WindowFromPoint($endPt)) -eq $process.Id) 'Selection leaves fixture'
    MoveMouse $dragX $dragY
    Start-Sleep -Milliseconds 100
    [FloatTodoUiTest]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
    Start-Sleep -Milliseconds 65
    try {
        foreach ($step in 1..4) {
            MoveMouse ([int]($dragX+$step*$dragWidth/4)) $dragY
            Start-Sleep -Milliseconds 40
        }
    } finally { [FloatTodoUiTest]::mouse_event(4,0,0,0,[UIntPtr]::Zero) }
    $selection = WaitFor { $text.GetSelection()[0].GetText(-1) }
    $selectedAt = Offset $text ($text.GetSelection()[0])
    Click (ById 'MoreButton')
    [void](WaitFor { ById 'MoreArchive' })
    Keys '{ESC}'
    Require ($text.GetSelection()[0].GetText(-1) -eq $selection -and (Offset $text ($text.GetSelection()[0])) -eq $selectedAt) 'More lost the selected range'
    Click (ById 'DoneButton')
    $r = (WaitFor { ById 'DisplayText' }).Current.BoundingRectangle
    ClickAt ([int]($r.X+40)) ([int]($r.Y+65)) -right
    Click (WaitFor { ByName 'Set time' })
    Click (WaitFor { ByName ('Custom time'+[char]0x2026) })
    [void](WaitFor { ByName 'Time mode' })
    Click (WaitFor { ByName '30 min' })
    Click (WaitFor { ByName 'Start countdown' })
    [void](WaitFor { (([IO.File]::ReadAllText($file) | ConvertFrom-Json).Memos | Where-Object CountdownMinutes -eq 30) })
    ClickAt ([int]($r.X+40)) ([int]($r.Y+45)) -right
    Click (WaitFor { ByName 'Change time' })
    Click (WaitFor { ByName 'Clear time' })
    [void](WaitFor { !(([IO.File]::ReadAllText($file) | ConvertFrom-Json).Memos | Where-Object CountdownMinutes -eq 30) })

    # An old unload notification can arrive after the same ListView container is reused.
    foreach ($round in 1..3) {
        Click (ByName 'Archive')
        $filed = WaitFor { $e=ById 'DisplayText'; if ($e -and $e.Current.Name.Trim() -eq 'Filed note') { $e } }
        if ($round -eq 1) {
            Click $filed
            [void](WaitFor { ById 'BodyEditor' })
            $listBounds = (ById 'CardsList').Current.BoundingRectangle
            ClickAt ([int]($listBounds.Left+40)) ([int]($listBounds.Bottom-20))
            [void](WaitFor { !(ById 'BodyEditor') })
        }
        Click (ByName 'Notes')
        $returned = WaitFor { $e=ById 'DisplayText'; if ($e -and $e.Current.Name.StartsWith('Line 01')) { $e } }
        $bounds = $returned.Current.BoundingRectangle
        ClickAt ([int]($bounds.Left+40)) ([int]($bounds.Top+14))
        [void](WaitFor { ById 'BodyEditor' })
        Click (WaitFor { ById 'DoneButton' })
        [void](WaitFor { !(ById 'BodyEditor') })
    }

    Click (WaitFor { ByName 'New note' })
    $box = WaitFor { ById 'BodyEditor' }
    $id = $box.GetRuntimeId() -join '.'
    Click (ByName 'New note')
    Start-Sleep -Milliseconds 250
    Require (((ById 'BodyEditor').GetRuntimeId() -join '.') -eq $id) 'Repeated add replaced the draft'
    $r = (ById 'DisplayText').Current.BoundingRectangle
    ClickAt ([int]($r.X+45)) ([int]($r.Y+45))
    $box = WaitFor { $e=ById 'BodyEditor'; if ($e -and (ValueOf $e).Current.Value) { $e } }
    Require $box.Current.HasKeyboardFocus 'Switching from a blank draft did not focus the target'
    Keys '^{ENTER}'
    [void](WaitFor { !(ById 'BodyEditor') })
    Keys '{ENTER}'
    [void](WaitFor { ById 'BodyEditor' })
    Keys '^n'
    $box = WaitFor { ById 'BodyEditor' }
    Require ((ValueOf $box).Current.Value -eq '') 'Ctrl+N did not open a blank draft'
    (ValueOf $box).SetValue('First quick note')
    Keys '^+{ENTER}'
    $box = WaitFor { ById 'BodyEditor' }
    Require ((ValueOf $box).Current.Value -eq '' -and $box.Current.HasKeyboardFocus) 'Save and continue lost focus'
    [void](WaitFor { ([IO.File]::ReadAllText($file)).Contains('First quick note') })

    Keys '{ESC}'
    Keys '^f'
    $search = WaitFor { ById 'SearchBox' }
    (ValueOf $search).SetValue('Filed note')
    [void](WaitFor { ByName 'No matching notes' })
    Click (ById 'BothLists')
    [void](WaitFor { CardText 'Filed note' })
    Click (ByName 'Close search')
    Keys '^n'
    $box = WaitFor { ById 'BodyEditor' }
    (ValueOf $box).SetValue('Undo sample')
    [void](WaitFor { ById 'SavedLabel' })
    Click (ById 'MoreButton')
    Click (WaitFor { ById 'MoreArchive' })
    Click (WaitFor { ById 'UndoButton' })
    Click (WaitFor { CardText 'Undo sample' })
    Click (WaitFor { ById 'MoreButton' })
    Click (WaitFor { ByName 'Delete task' })
    [void](WaitFor { ById 'UndoButton' })
    Keys '^z'
    [void](WaitFor { CardText 'Undo sample' })

    # Exercise native paste when the clipboard can be restored as plain text.
    $clipboard = [Windows.Forms.Clipboard]::GetDataObject()
    $formats = if ($clipboard) { $clipboard.GetFormats($false) }
    $plain = @($formats | Where-Object { $_ -and $_ -notin @('Text','UnicodeText','OEMText','Locale','System.String') }).Count -eq 0
    if ($plain) {
        $wasText = [Windows.Forms.Clipboard]::ContainsText()
        $originalText = if ($wasText) { [Windows.Forms.Clipboard]::GetText() }
        try {
            Keys '^n'
            [void](WaitFor { ById 'BodyEditor' })
            [Windows.Forms.Clipboard]::SetText("Split alpha" + [char]13 + [char]10 + "Split beta")
            Keys '^v'
            Click (WaitFor { ById 'SplitButton' })
            Click (WaitFor { ByName 'Split notes' })
            [void](WaitFor { CardText 'Split alpha' })
            [void](WaitFor { CardText 'Split beta' })
            Click (ById 'UndoButton')
            [void](WaitFor { (([IO.File]::ReadAllText($file) | ConvertFrom-Json).Memos | Where-Object { $_.Text -match 'Split alpha\s+Split beta' }) })
            'PASS: native multiline paste, preview, split and undo.'
        } finally {
            if ([Windows.Forms.Clipboard]::GetText() -eq ("Split alpha"+[char]13+[char]10+"Split beta")) {
                if ($wasText) { [Windows.Forms.Clipboard]::SetText($originalText) } else { [Windows.Forms.Clipboard]::Clear() }
            }
        }
    } else { 'Clipboard contains compound data. Preserved it and skipped the live paste scenario.' }

    Click (ByName 'Window actions')
    Click (WaitFor { ByName 'Settings' })
    $shortcut = WaitFor { ById 'ShortcutBox' }
    $reserved = [FloatTodoUiTest]::RegisterHotKey([IntPtr]::Zero,0x3331,7,0x38)
    try {
        if ($reserved) {
            (ValueOf $shortcut).SetValue('Ctrl+Alt+Shift+8')
            Click (ByName 'Apply')
            [void](WaitFor { $el=ById 'ShortcutStatus'; if ($el -and $el.Current.Name.Contains('still active')) {$el} })
        }
        (ValueOf $shortcut).SetValue('Ctrl+Alt+Shift+9')
        Click (ByName 'Apply')
        [void](WaitFor { ByName 'Shortcut is active' })
    } finally { if ($reserved) { [void][FloatTodoUiTest]::UnregisterHotKey([IntPtr]::Zero,0x3331) } }
    Click (ById 'ShortcutBehavior')
    Click (WaitFor { ByName 'Start a quick note' })
    Start-Sleep -Milliseconds 300
    (ByName 'Back').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void](WaitFor { ByName 'New note' })

    $sink = New-Object Windows.Forms.Form
    $sink.Text = 'FloatTodo focus regression'
    $sink.StartPosition = 'Manual'
    $sink.Left = 12; $sink.Top = 60; $sink.Width = 170; $sink.Height = 80
    $sink.ShowInTaskbar = $false
    try {
        $sink.Show(); $sink.Activate()
        [Windows.Forms.Application]::DoEvents()
        [void][FloatTodoUiTest]::SetForegroundWindow($sink.Handle)
        [void](WaitFor { [FloatTodoUiTest]::GetForegroundWindow() -eq $sink.Handle })
        [Windows.Forms.SendKeys]::SendWait('^%+9')
        $box = WaitFor { $el=ById 'BodyEditor'; if ($el -and $el.Current.HasKeyboardFocus) {$el} }
        (ValueOf $box).SetValue('Captured from another app')
        Keys '^{ENTER}'
        [void](WaitFor { [FloatTodoUiTest]::GetForegroundWindow() -eq $sink.Handle })
        Require (([IO.File]::ReadAllText($file)).Contains('Captured from another app')) 'Focus returned before the capture was saved'
        Require (([FloatTodoUiTest]::GetWindowLongPtr($hwnd,-20).ToInt64() -band 8) -ne 0) 'A normal foreground window cleared the pin'
        [void][FloatTodoUiTest]::SetWindowPos($hwnd,[IntPtr](-2),0,0,0,0,0x13)
        [void][FloatTodoUiTest]::SetForegroundWindow($hwnd)
        [void](WaitFor { ([FloatTodoUiTest]::GetWindowLongPtr($hwnd,-20).ToInt64() -band 8) -ne 0 })
        'PASS: shortcut conflict, registration, cross-app capture, focus return and topmost repair.'
    } finally { $sink.Close(); $sink.Dispose() }
    Click (ByName 'New note')
    $box = WaitFor { ById 'BodyEditor' }

    # Block just this fixture's staging path. Normal WM_CLOSE must preserve the live edit.
    $blocked = $file+'.tmp'
    [void](New-Item -ItemType Directory -Path $blocked)
    (ValueOf $box).SetValue('Recovered final edit')
    [void](WaitFor { ByName 'Retry save' })
    CloseFixture
    Start-Sleep -Milliseconds 400
    Require (!$process.HasExited -and (ById 'BodyEditor')) 'A failed close discarded the editor'
    Rename-Item -LiteralPath $blocked -NewName 'simulated-write-failure'
    Click (WaitFor { ByName 'Retry save' })
    [void](WaitFor { ([IO.File]::ReadAllText($file)).Contains('Recovered final edit') })
    CloseFixture
    Require ($process.WaitForExit(6000)) 'Normal close did not finish after recovery'
    $passed = $true
    'PASS: Unicode and linked text, first-click caret, dragged selection, menu selection, context time, recycled cards, draft reuse, switching, keyboard capture, retry and close.'
} catch {
    Write-Host $_.ScriptStackTrace
    if ($root -and !$process.HasExited) {
        $visible = $root.FindAll($scope,[Windows.Automation.Condition]::TrueCondition) | Where-Object { !$_.Current.IsOffscreen }
        $visible | Select-Object -First 65 | ForEach-Object { Write-Host ($_.Current.AutomationId + ' ' + ($_.Current.Name -replace '\s+', ' ').Trim().Substring(0,[Math]::Min(50,($_.Current.Name -replace '\s+', ' ').Trim().Length))) }
    }
    throw
} finally {
    [void][FloatTodoUiTest]::SetCursorPos($cursor.X,$cursor.Y)
    if (!$process.HasExited -and $hwnd) {
        if ($blocked -and [IO.Directory]::Exists($blocked)) { Rename-Item -LiteralPath $blocked -NewName 'released-write-failure' }
        CloseFixture
        [void]$process.WaitForExit(6000)
    }
    if ($passed -and $process.HasExited) {
        $owned = Get-Item -LiteralPath $fixture
        $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar)
        if ($owned.Parent.FullName -eq $tempRoot -and $owned.Name -match '^FloatTodo-UI-[a-f0-9]{32}$') {
            Remove-Item -LiteralPath $owned.FullName -Recurse -Force
        }
    }
}
