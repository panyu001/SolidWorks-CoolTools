# 反射检查：草图识别 + 草图尺寸标注相关 API 是否存在（不启动 SOLIDWORKS）
$ErrorActionPreference = 'Continue'
$dir = 'D:\Program Files\SOLIDWORKS Corp\SOLIDWORKS'
$asm = [Reflection.Assembly]::LoadFrom((Join-Path $dir 'SolidWorks.Interop.sldworks.dll'))

function DumpType($name, $filter) {
    $t = $asm.GetType("SolidWorks.Interop.sldworks.$name")
    Write-Output ("--- " + $name + " ---")
    if ($t -eq $null) { Write-Output '  NOT FOUND'; return }
    $t.GetMembers() | Where-Object { $_.Name -match $filter } | ForEach-Object { Write-Output ("  " + $_.ToString()) }
}

DumpType 'IModelDoc2' 'AddDimension2|SketchManager|SelectByID2'
DumpType 'ISketchManager' 'ActiveSketch|InsertSketch|GetSketch'
DumpType 'ISketch' 'ModelToSketchTransform|GetSketchPoints2|GetSketchSegments|GetSketchPoints'
DumpType 'ISketchArc' 'GetCenterPoint2|GetRadius|GetStartPoint2|GetEndPoint2'
DumpType 'IMathTransform' 'Inverse'
DumpType 'IMathPoint' 'MultiplyTransform|ArrayData'
DumpType 'IMathUtility' 'CreatePoint|CreateTransform'
DumpType 'ISketchPoint' 'Select4|X|Y|Z'
DumpType 'IDisplayDimension' 'GetDimension2|SetText'
DumpType 'IDimension' 'FullName|Value'
