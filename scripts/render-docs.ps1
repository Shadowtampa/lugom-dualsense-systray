# Gera docs/icons.png, docs/logo.png e docs/app.ico usando o proprio codigo de desenho do app.
# Uso: powershell -ExecutionPolicy Bypass -File scripts\render-docs.ps1
param([string]$Repo = (Split-Path -Parent $PSScriptRoot), [string]$Work = (Join-Path (Split-Path -Parent $PSScriptRoot) 'obj'))
New-Item -ItemType Directory -Force $Work | Out-Null
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$env:TMP = $Work; $env:TEMP = $Work
$exe = Join-Path $Work 'render.exe'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /out:$exe /r:System.Windows.Forms.dll /r:System.Drawing.dll (Join-Path $Repo 'src\DualSenseBattery.cs')
if ($LASTEXITCODE -ne 0) { throw 'compile failed' }

$asm = [Reflection.Assembly]::LoadFile($exe)
$tApp = $asm.GetType('DualSenseBattery.TrayApp')
$tStatus = $asm.GetType('DualSenseBattery.ControllerStatus')
$tState = $asm.GetType('DualSenseBattery.ChargeState')
$flags = [Reflection.BindingFlags]'NonPublic,Static'
$mNumber = $tApp.GetMethod('DrawNumber', $flags)
$mBattery = $tApp.GetMethod('DrawBattery', $flags)
$mDisc = $tApp.GetMethod('DrawDisconnected', $flags)

function New-Status($pct, $state) {
    $s = [Activator]::CreateInstance($tStatus)
    $tStatus.GetField('Percent').SetValue($s, $pct)
    $tStatus.GetField('State').SetValue($s, [Enum]::Parse($tState, $state))
    return $s
}

function New-Graphics($bmp) {
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'
    return $g
}

# ---- Prévia dos ícones (fundo escuro, como a barra de tarefas do Windows 11)
$cases = @(
    @{ P = 80;  S = 'Discharging'; L = '80%' },
    @{ P = 40;  S = 'Discharging'; L = '40%' },
    @{ P = 10;  S = 'Discharging'; L = '10%' },
    @{ P = 50;  S = 'Charging';    L = 'Carregando' },
    @{ P = 100; S = 'Full';        L = 'Carregado' },
    @{ P = -1;  S = '';            L = 'Desconectado' }
)
$icon = 64; $cell = 150; $padTop = 60; $rowH = 130
$w = $cell * $cases.Count + 40; $h = $padTop + $rowH * 2 + 10
$bmp = New-Object Drawing.Bitmap $w, $h
$g = New-Graphics $bmp
$g.Clear([Drawing.Color]::FromArgb(32, 32, 32))
$fLabel = New-Object Drawing.Font 'Segoe UI', 14, ([Drawing.FontStyle]::Regular), ([Drawing.GraphicsUnit]::Pixel)
$fRow = New-Object Drawing.Font 'Segoe UI Semibold', 15, ([Drawing.FontStyle]::Regular), ([Drawing.GraphicsUnit]::Pixel)
$gray = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(170, 170, 170))
$white = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(235, 235, 235))
$center = New-Object Drawing.StringFormat; $center.Alignment = 'Center'
$g.DrawString(('Modo n' + [char]0xFA + 'mero (padr' + [char]0xE3 + 'o)'), $fRow, $white, 20, 18)
$g.DrawString('Modo bateria', $fRow, $white, 20, $padTop + $rowH - 8)

for ($row = 0; $row -lt 2; $row++) {
    for ($i = 0; $i -lt $cases.Count; $i++) {
        $c = $cases[$i]
        $x = 20 + $i * $cell + ($cell - $icon) / 2
        $y = $padTop + $row * $rowH + 10 + ($row * 18)
        $ib = New-Object Drawing.Bitmap $icon, $icon
        $ig = New-Graphics $ib
        if ($c.P -lt 0) { $mDisc.Invoke($null, @($ig, $icon)) | Out-Null }
        else {
            $m = if ($row -eq 0) { $mNumber } else { $mBattery }
            $m.Invoke($null, @($ig, $icon, (New-Status $c.P $c.S))) | Out-Null
        }
        $ig.Dispose()
        $g.DrawImage($ib, [int]$x, [int]$y, $icon, $icon)
        $ib.Dispose()
        $g.DrawString($c.L, $fLabel, $gray, (New-Object Drawing.RectangleF ((20 + $i * $cell), ($y + $icon + 8), $cell, 24)), $center)
    }
}
$g.Dispose()
$bmp.Save((Join-Path $Repo 'docs\icons.png'), [Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()

# ---- Ícone do app (.ico com PNGs embutidos)
function Render-AppIcon($size) {
    $b = New-Object Drawing.Bitmap $size, $size
    $gg = New-Graphics $b
    $gg.Clear([Drawing.Color]::Transparent)
    $r = $size * 0.2; $d = $r * 2
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90); $path.AddArc($size - $d - 1, 0, $d, $d, 270, 90)
    $path.AddArc($size - $d - 1, $size - $d - 1, $d, $d, 0, 90); $path.AddArc(0, $size - $d - 1, $d, $d, 90, 90)
    $path.CloseFigure()
    $bg = New-Object Drawing.Drawing2D.LinearGradientBrush ((New-Object Drawing.Point 0, 0), (New-Object Drawing.Point 0, $size), [Drawing.Color]::FromArgb(40, 120, 230), [Drawing.Color]::FromArgb(20, 70, 170))
    $gg.FillPath($bg, $path)
    $inner = [int]($size * 0.78)
    $gg.TranslateTransform(($size - $inner) / 2 + $size * 0.02, ($size - $inner) / 2)
    $mBattery.Invoke($null, @($gg, $inner, (New-Status 70 'Discharging'))) | Out-Null
    $gg.Dispose()
    $ms = New-Object IO.MemoryStream
    $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
    return ,$ms.ToArray()
}
$sizes = 256, 64, 48, 32, 16
$pngs = @(); foreach ($s in $sizes) { $pngs += ,(Render-AppIcon $s) }
$out = New-Object IO.MemoryStream
$bw = New-Object IO.BinaryWriter $out
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]$pngs[$i].Length); $bw.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Flush()
[IO.File]::WriteAllBytes((Join-Path $Repo 'docs\app.ico'), $out.ToArray())
[IO.File]::WriteAllBytes((Join-Path $Repo 'docs\logo.png'), $pngs[0])
'ok'
