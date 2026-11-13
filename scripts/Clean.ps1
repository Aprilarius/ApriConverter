[CmdletBinding(SupportsShouldProcess=$true)]
param()
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$prefix=$root+[IO.Path]::DirectorySeparatorChar
$targets=@()
foreach($area in @('src','tests')){
    foreach($project in Get-ChildItem -LiteralPath (Join-Path $root $area) -Directory){
        foreach($name in @('bin','obj')){$targets+=Join-Path $project.FullName $name}
    }
}
foreach($name in @('artifacts','.build')){$targets+=Join-Path $root $name}
# Inspect all targets before deleting any. Keep tools, source, data and reference.
$existing=@()
foreach($target in $targets){
    $absolute=[IO.Path]::GetFullPath($target)
    if(-not $absolute.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)){throw 'Cleanup path escaped project'}
    if(Test-Path -LiteralPath $absolute){
        $ancestor=$absolute
        while($ancestor.Length -ge $root.Length){
            if((Get-Item -LiteralPath $ancestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Refusing cleanup through a reparse point: $ancestor"}
            if($ancestor -eq $root){break}
            $ancestor=Split-Path $ancestor -Parent
        }
        $item=Get-Item -LiteralPath $absolute -Force
        if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or @(Get-ChildItem -LiteralPath $absolute -Force -Recurse -Attributes ReparsePoint).Count){throw "Refusing cleanup of reparse points: $absolute"}
        $existing+=$absolute
    }
}
foreach($target in $existing){
    if($PSCmdlet.ShouldProcess($target,'Remove generated build/test output recursively')){Remove-Item -LiteralPath $target -Recurse -Force}
}
