param(
    [string]$CatalogPath=(Join-Path $PSScriptRoot '../src/Apriconverter.Desktop/Assets/Localization/messages.json'),
    [string]$XamlDirectory=(Join-Path $PSScriptRoot '../src/Apriconverter.Desktop')
)
$ErrorActionPreference='Stop'
$rows=@(Get-Content -LiteralPath $CatalogPath -Raw -Encoding utf8 | ConvertFrom-Json)
$keys=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$sources=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
function Slots([string]$value) { return (@([regex]::Matches($value,'\{\d+\}')|ForEach-Object Value|Sort-Object) -join ',') }
function Numbers([string]$value) { return (@([regex]::Matches(($value -replace '\{\d+\}',''),'\d+(?:[.,]\d+)?')|ForEach-Object {$_.Value.Replace(',','.')}|Sort-Object) -join ',') }
foreach($row in $rows){
    if([string]::IsNullOrWhiteSpace($row.source) -or !$sources.Add($row.source)){throw 'Empty or duplicate localization source'}
    $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($row.source)))
    if(!$keys.Add('Text.'+$hash.Substring(0,16))){throw 'Localization resource collision'}
    foreach($language in @('en','az','it','de')){
        $value=$row.$language
        if([string]::IsNullOrWhiteSpace($value) -or $value -match '[А-Яа-яЁё]'){throw "Missing translation: $language / $($row.source)"}
        if((Slots $value) -ne (Slots $row.source)){throw "Placeholder mismatch: $language / $($row.source)"}
        if((Numbers $value) -ne (Numbers $row.source)){throw "Numeric constraint mismatch: $language / $($row.source)"}
    }
    foreach($index in $row.translateArguments){if($row.source -notmatch ('\{'+$index+'\}')){throw 'Invalid translated argument index'}}
}
if($rows.Count -lt 778){throw 'Incomplete localization catalog'}
$xamlCount=0;$references=0
foreach($file in Get-ChildItem -LiteralPath $XamlDirectory -Filter '*.axaml' -Recurse){
    if($file.FullName -match '[\\/](bin|obj)[\\/]'){continue}
    $xml=[xml](Get-Content -LiteralPath $file.FullName -Raw -Encoding utf8);$xamlCount++
    foreach($attribute in $xml.SelectNodes('//@*')){
        if($attribute.Value -match '^\{DynamicResource (Text\.[A-F0-9]+)\}$'){
            $references++;if(!$keys.Contains($Matches[1])){throw "Missing resource: $($file.Name) / $($attribute.Value)"}
        }
        if($attribute.Name -in @('Text','Content','Title','Header','PlaceholderText','ToolTip.Tip','AutomationProperties.Name') -and $attribute.Value -notmatch '^\{' -and $attribute.Value -match '[А-Яа-яЁё]'){
            throw "Unlocalized XAML attribute: $($file.Name) / $($attribute.Value)"
        }
    }
}
Write-Output "PASS localization_catalog $($rows.Count) entries, four complete translations, placeholders and numeric constraints"
Write-Output "PASS localization_xaml $xamlCount files, $references resolved resource references"
