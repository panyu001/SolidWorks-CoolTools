# 只读探针：连接正在运行的 SOLIDWORKS，读取当前草图里的圆/圆弧中心点。
# 不修改任何模型，仅打印信息。
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$swdir = 'D:\Program Files\SOLIDWORKS Corp\SOLIDWORKS'
if (-not (Test-Path $swdir)) { $swdir = 'C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS' }

Add-Type -Path (Join-Path $swdir 'SolidWorks.Interop.sldworks.dll')
Add-Type -Path (Join-Path $swdir 'SolidWorks.Interop.swconst.dll')

try {
    $sw = [Runtime.InteropServices.Marshal]::GetActiveObject('SldWorks.Application')
} catch {
    Write-Output "未连接到正在运行的 SOLIDWORKS：$($_.Exception.Message)"
    exit 1
}
Write-Output ("SOLIDWORKS 版本: " + $sw.RevisionNumber())

$model = $sw.IActiveDoc2
if ($null -eq $model) { Write-Output '没有打开任何文档。'; exit 1 }
Write-Output ("活动文档: " + $model.GetTitle())
Write-Output ("文档类型: " + $model.GetType() + "  (1=零件 2=装配 3=工程图)")

$sketch = $null
try {
    $sk = $model.SketchManager.ActiveSketch
    if ($null -ne $sk) { $sketch = $sk; Write-Output '状态: 正处在草图编辑状态' }
} catch { }

if ($null -eq $sketch) {
    Write-Output '状态: 没有正在编辑的草图，遍历特征列出草图特征'
    $feat = $model.IFirstFeature()
    while ($null -ne $feat) {
        try {
            $tn = $feat.GetTypeName2()
            if ($tn -match 'Sketch') {
                $s = $feat.GetSpecificFeature2()
                $is3d = if ($null -ne $s) { $s.Is3D() } else { '?' }
                Write-Output ("  草图特征: " + $feat.Name + " | type=" + $tn + " | Is3D=" + $is3d)
            }
        } catch { }
        $feat = $feat.IGetNextFeature()
    }
    exit 0
}

$raw = $sketch.GetSketchSegments()
$arr = $null
if ($null -ne $raw) { $arr = @($raw) }
if ($null -eq $arr -or $arr.Count -eq 0) { Write-Output '草图里没有实体。'; exit 0 }

Write-Output ("草图实体数: " + $arr.Count)
Write-Output ('--- 实体明细 ---')

$circles = @()
foreach ($seg in $arr) {
    try {
        $t = $seg.GetType()
        # swSketchLINE=0 swSketchARC=1 swSketchELLIPSE=2 swSketchSPLINE=3 swSketchTEXT=4
        if ($t -eq 1) {
            $arc = [SolidWorks.Interop.sldworks.ISketchArc]$seg
            $c = $arc.GetCenterPoint2()
            $sp = $arc.GetStartPoint2()
            $ep = $arc.GetEndPoint2()
            $r = $arc.GetRadius()
            $isFull = ([math]::Abs($sp.X - $ep.X) -lt 1e-9) -and ([math]::Abs($sp.Y - $ep.Y) -lt 1e-9) -and ([math]::Abs($sp.Z - $ep.Z) -lt 1e-9)
            Write-Output ("  ARC  圆=" + $isFull + " 中心(m)=(" + $c.X.ToString('F6') + ", " + $c.Y.ToString('F6') + ", " + $c.Z.ToString('F6') + ") 半径(mm)=" + ($r*1000).ToString('F3'))
            if ($isFull) {
                $circles += [pscustomobject]@{ X = $c.X * 1000; Y = $c.Y * 1000; Z = $c.Z * 1000; R = $r * 1000 }
            }
        }
        elseif ($t -eq 0) {
            $line = [SolidWorks.Interop.sldworks.ISketchLine]$seg
            $a = $line.GetStartPoint2(); $b = $line.GetEndPoint2()
            Write-Output ("  LINE (" + ($a.X*1000).ToString('F3') + "," + ($a.Y*1000).ToString('F3') + ") -> (" + ($b.X*1000).ToString('F3') + "," + ($b.Y*1000).ToString('F3') + ") mm")
        }
        else {
            Write-Output ("  其他实体 type=" + $t)
        }
    } catch {
        Write-Output ("  实体读取异常: " + $_.Exception.Message)
    }
}

if ($circles.Count -gt 0) {
    Write-Output ('--- 圆孔统计 (mm，模型坐标系) ---')
    Write-Output ("完整圆数量: " + $circles.Count)
    $sorted = $circles | Sort-Object X, Y
    $leftBottom = $sorted[0]
    Write-Output ("左下角圆(按X再按Y): 中心=(" + $leftBottom.X.ToString('F3') + ", " + $leftBottom.Y.ToString('F3') + ") 半径=" + $leftBottom.R.ToString('F3'))
    foreach ($c in $sorted) {
        Write-Output ("  孔 (" + $c.X.ToString('F3') + ", " + $c.Y.ToString('F3') + ") R=" + $c.R.ToString('F3') + "  相对左下 X=" + ($c.X - $leftBottom.X).ToString('F3') + " Y=" + ($c.Y - $leftBottom.Y).ToString('F3'))
    }
}
