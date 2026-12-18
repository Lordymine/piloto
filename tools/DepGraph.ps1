<#
.SYNOPSIS
    Generates the dependency graph between Piloto's production .cs files.

.DESCRIPTION
    Reads every production .cs file (src/, excluding bin/ and obj/) and writes a Mermaid graph:
      - default (docs/dependency-graph.mmd): one node per file, grouped by folder (src/Piloto/<Area>), and an arrow
        "file -> file it uses";
      - with -Folders: one node per area folder and an arrow "folder -> folder it uses", labeled with the number of
        file-to-file arrows behind it (this is the folder diagram in docs/architecture.md).
    Cycles are highlighted: A <-> B pairs (red double arrow) and strongly connected components (red nodes, listed in
    the file header).

    How "uses" is decided (a textual heuristic, without compiling):
      1. Comments (including ///), quoted strings and characters are removed; the identifiers remain.
      2. If file A mentions the name of a top-level type (class, struct, record, interface, enum, delegate) declared
         in file B, then A -> B. Nested types do not count on their own: whoever uses them mentions the outer type.
         A name declared in A itself resolves to A (no arrow). A name declared in several files (partial types) links
         to all of them.
      3. A name after a dot (WindowsApps.Snapshot, GraphicsUnit.Pixel) is a member of something else and does not
         count; Piloto.<Area>.Type counts as the bare Type.
    Only types count: members are not indexed.

    The result is deterministic: files, names and arrows in ordinal order; UTF-8 output without BOM, LF line endings.
    Run it twice and compare: the file must come out identical.

.EXAMPLE
    pwsh -NoProfile -File tools/DepGraph.ps1
    pwsh -NoProfile -File tools/DepGraph.ps1 -Folders -Output obj/grafo-folders.mmd
    pwsh -NoProfile -File tools/DepGraph.ps1 -Output obj/grafo-test.mmd -Explain
#>
[CmdletBinding()]
param(
    [string]$Root = (Split-Path $PSScriptRoot),
    [string]$Output = 'docs/dependency-graph.mmd',
    # One node per area folder instead of one per file.
    [switch]$Folders,
    # Shows, for each arrow, the names that created it (to check the heuristic).
    [switch]$Explain
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$ordinal = [StringComparer]::Ordinal

# ---- 1. Production files ------------------------------------------------------------------------------------------------
# Production code lives in src/ (src/Piloto/<Area>); tests live in tests/.
$excluded = '/(bin|obj)/'
$files = Get-ChildItem -LiteralPath (Join-Path $Root 'src') -Recurse -File -Filter *.cs |
    ForEach-Object { [IO.Path]::GetRelativePath($Root, $_.FullName).Replace('\', '/') } |
    Where-Object { $_ -notmatch $excluded }
$files = [string[]]@($files)
[Array]::Sort($files, $ordinal)

# ---- 2. Code without comments or strings --------------------------------------------------------------------------
# Raw strings ("""..."""), verbatim (@"..."), interpolated and regular ones; then block and line comments.
function Get-Code([string]$text) {
    $text = [regex]::Replace($text, '"""[\s\S]*?"""', '""')
    $text = [regex]::Replace($text, '\$?@"(?:[^"]|"")*"', '""')
    $text = [regex]::Replace($text, '@?\$?"(?:\\.|[^"\\\n])*"', '""')
    $text = [regex]::Replace($text, "'(?:\\.|[^'\\\n])'", "''")
    $text = [regex]::Replace($text, '/\*[\s\S]*?\*/', ' ')
    $text = [regex]::Replace($text, '//[^\n]*', ' ')
    # using and namespace are not usage; Piloto.<Area>.Type counts as the bare Type.
    $text = [regex]::Replace($text, '(?m)^\s*(?:global\s+)?using\s+[\w.]+\s*;|^\s*namespace\s+[\w.]+\s*;', ' ')
    $text = [regex]::Replace($text, '\bPiloto\s*\.\s*[A-Za-z_]\w*\s*\.\s*', '')
    return $text
}

$code = [Collections.Generic.Dictionary[string, string]]::new($ordinal)
foreach ($f in $files) { $code[$f] = Get-Code ([IO.File]::ReadAllText((Join-Path $Root $f))) }

# ---- 3. Who declares each type ---------------------------------------------------------------------------------------
$typeOwners = [Collections.Generic.SortedDictionary[string, Collections.Generic.SortedSet[string]]]::new($ordinal)

function Add-Owner($map, [string]$name, [string]$file) {
    if (-not $map.ContainsKey($name)) { $map[$name] = [Collections.Generic.SortedSet[string]]::new($ordinal) }
    [void]$map[$name].Add($file)
}

$typePattern = '\b(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?|delegate\s+[\w<>\[\],.? ]+?)\s+([A-Za-z_]\w*)'

foreach ($f in $files) {
    $text = $code[$f]
    # Top-level types only: a nested type is referenced through the outer type, and its short name collides with
    # common names (GraphicsUnit.Pixel, Style, Status).
    $blockNamespace = [regex]::Match($text, '\bnamespace\s+[\w.]+\s*\{')
    foreach ($m in [regex]::Matches($text, $typePattern)) {
        $before = $text.Substring(0, $m.Index)
        $depth = ([regex]::Matches($before, '\{')).Count - ([regex]::Matches($before, '\}')).Count
        if ($blockNamespace.Success -and $blockNamespace.Index -lt $m.Index) { $depth-- }
        if ($depth -eq 0) { Add-Owner $typeOwners $m.Groups[1].Value $f }
    }
}

# ---- 4. Arrows ----------------------------------------------------------------------------------------------------
$edges = [Collections.Generic.SortedDictionary[string, Collections.Generic.SortedSet[string]]]::new($ordinal)
foreach ($f in $files) { $edges[$f] = [Collections.Generic.SortedSet[string]]::new($ordinal) }
$why = [Collections.Generic.SortedDictionary[string, Collections.Generic.SortedSet[string]]]::new($ordinal)
function Add-Edge([string]$from, [string]$to, [string]$name) {
    [void]$script:edges[$from].Add($to)
    $key = "$from -> $to"
    if (-not $script:why.ContainsKey($key)) { $script:why[$key] = [Collections.Generic.SortedSet[string]]::new($script:ordinal) }
    [void]$script:why[$key].Add($name)
}

foreach ($f in $files) {
    $text = $code[$f]
    # Type names: the bare identifier (Piloto.<Area>.X has already become X in Get-Code).
    # After another dot (WindowsApps.Snapshot, GraphicsUnit.Pixel) it is a member of something else, not a type here.
    $typeTokens = [Collections.Generic.SortedSet[string]]::new($ordinal)
    foreach ($m in [regex]::Matches($text, '(?<!\.\s*)\b[A-Za-z_]\w*\b')) { [void]$typeTokens.Add($m.Value) }
    foreach ($t in $typeTokens) {
        if (-not $typeOwners.ContainsKey($t)) { continue }
        $owners = $typeOwners[$t]
        if ($owners.Contains($f)) { continue }                     # resolves within the file itself
        foreach ($o in $owners) { Add-Edge $f $o $t }
    }
}

# -Folders mode: arrows between files become arrows between folders (with the count); arrows within a folder are dropped.
function Get-Folder([string]$file) { $d = [IO.Path]::GetDirectoryName($file); if ($d) { $d.Replace('\', '/') } else { '(root)' } }
$weight = @{}
if ($Folders) {
    $folderEdges = [Collections.Generic.SortedDictionary[string, Collections.Generic.SortedSet[string]]]::new($ordinal)
    $folderNames = @($files | ForEach-Object { Get-Folder $_ } | Sort-Object -Unique -CaseSensitive)
    foreach ($d in $folderNames) { $folderEdges[$d] = [Collections.Generic.SortedSet[string]]::new($ordinal) }
    foreach ($a in $files) {
        foreach ($b in $edges[$a]) {
            $fa = Get-Folder $a; $fb = Get-Folder $b
            if ($fa -eq $fb) { continue }
            [void]$folderEdges[$fa].Add($fb)
            $k = "$fa|$fb"; $weight[$k] = 1 + ($(if ($weight.ContainsKey($k)) { $weight[$k] } else { 0 }))
        }
    }
    $edges = $folderEdges
    $files = [string[]]@($folderNames)
    [Array]::Sort($files, $ordinal)
}

# ---- 5. Cycles: mutual pairs and strongly connected components (Tarjan, in ordinal order) ---------------------------
$mutual = [Collections.Generic.List[string[]]]::new()
foreach ($a in $files) { foreach ($b in $edges[$a]) { if ($ordinal.Compare($a, $b) -lt 0 -and $edges[$b].Contains($a)) { $mutual.Add(@($a, $b)) } } }

$index = @{}; $low = @{}; $onStack = @{}; $stack = [Collections.Generic.Stack[string]]::new()
$sccs = [Collections.Generic.List[string[]]]::new(); $counter = 0
function Connect-Node([string]$v) {
    $script:index[$v] = $script:counter; $script:low[$v] = $script:counter; $script:counter++
    $script:stack.Push($v); $script:onStack[$v] = $true
    foreach ($w in $script:edges[$v]) {
        if (-not $script:index.ContainsKey($w)) { Connect-Node $w; $script:low[$v] = [Math]::Min($script:low[$v], $script:low[$w]) }
        elseif ($script:onStack[$w]) { $script:low[$v] = [Math]::Min($script:low[$v], $script:index[$w]) }
    }
    if ($script:low[$v] -eq $script:index[$v]) {
        $members = [Collections.Generic.List[string]]::new()
        do { $w = $script:stack.Pop(); $script:onStack[$w] = $false; $members.Add($w) } while ($w -ne $v)
        if ($members.Count -gt 1) { $arr = $members.ToArray(); [Array]::Sort($arr, $script:ordinal); $script:sccs.Add($arr) }
    }
}
foreach ($v in $files) { if (-not $index.ContainsKey($v)) { Connect-Node $v } }
$sccList = @($sccs | Sort-Object -Property @{ Expression = { $_.Count }; Descending = $true }, @{ Expression = { $_[0] } })
$inCycle = [Collections.Generic.SortedSet[string]]::new($ordinal)
foreach ($s in $sccList) { foreach ($m in $s) { [void]$inCycle.Add($m) } }

# ---- 6. Mermaid -----------------------------------------------------------------------------------------------------
function Get-Id([string]$file) { return 'f_' + ($file -replace '\.cs$', '' -replace '[^A-Za-z0-9]', '_') }
$edgeCount = 0; foreach ($f in $files) { $edgeCount += $edges[$f].Count }
$out = [Text.StringBuilder]::new()
function Add-Line([string]$s) { [void]$out.Append($s).Append("`n") }

Add-Line "%% Generated by tools/DepGraph.ps1$(if ($Folders) { ' -Folders' }). Do not edit by hand: run the script again."
Add-Line "%% $(if ($Folders) { 'Folders' } else { 'Files' }): $($files.Count) · arrows: $edgeCount · mutual pairs (A <-> B): $($mutual.Count) · cycles (components): $($sccList.Count)"
$n = 0
foreach ($s in $sccList) { $n++; Add-Line "%% Cycle $n ($($s.Count) nodes): $($s -join ', ')" }
Add-Line 'flowchart LR'
Add-Line '    classDef cycle fill:#fde2e1,stroke:#c0392b,color:#000'
Add-Line '    classDef normal fill:#eef2f7,stroke:#5b6b7f,color:#000'

if ($Folders) {
    foreach ($f in $files) {
        $cls = if ($inCycle.Contains($f)) { 'cycle' } else { 'normal' }
        $label = $f -replace '^src/Piloto/', ''
        Add-Line "    $(Get-Id $f)[""$label""]:::$cls"
    }
}
else {
    $folderList = @($files | ForEach-Object { Get-Folder $_ } | Sort-Object -Unique -CaseSensitive)
    [Array]::Sort($folderList, $ordinal)
    foreach ($folder in $folderList) {
        $sid = 'd_' + ($folder -replace '[^A-Za-z0-9]', '_')
        Add-Line "    subgraph $sid[""$folder""]"
        foreach ($f in $files) {
            if ((Get-Folder $f) -ne $folder) { continue }
            $cls = if ($inCycle.Contains($f)) { 'cycle' } else { 'normal' }
            Add-Line "        $(Get-Id $f)[""$([IO.Path]::GetFileName($f))""]:::$cls"
        }
        Add-Line '    end'
    }
}

# Mutual pairs first (double arrow, indexes 0..k-1 in red), then the single arrows.
$link = 0; $red = [Collections.Generic.List[int]]::new()
function Get-Label([string]$a, [string]$b) { if ($Folders) { "|$($weight["$a|$b"])|" } else { '' } }
foreach ($p in $mutual) {
    $label = if ($Folders) { "|$($weight["$($p[0])|$($p[1])"])/$($weight["$($p[1])|$($p[0])"])|" } else { '' }
    Add-Line "    $(Get-Id $p[0]) <-->$label $(Get-Id $p[1])"; $red.Add($link); $link++
}
foreach ($a in $files) {
    foreach ($b in $edges[$a]) {
        if ($edges[$b].Contains($a)) { continue }
        Add-Line "    $(Get-Id $a) -->$(Get-Label $a $b) $(Get-Id $b)"; $link++
    }
}
if ($red.Count -gt 0) { Add-Line "    linkStyle $($red -join ',') stroke:#c0392b,stroke-width:2px" }

if ($Explain) { foreach ($k in $why.Keys) { Write-Output "$k : $($why[$k] -join ', ')" } }
$target = Join-Path $Root $Output
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
[IO.File]::WriteAllText($target, $out.ToString(), [Text.UTF8Encoding]::new($false))
Write-Output "Graph: $Output · $($files.Count) $(if ($Folders) { 'folders' } else { 'files' }) · $edgeCount arrows · $($mutual.Count) mutual pairs · $($sccList.Count) cycles"
