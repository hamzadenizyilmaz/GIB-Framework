#Requires -Version 5.1
<#
.SYNOPSIS
    Resmî GİB ISO Schematron kaynaklarını (UBL-TR_Main_Schematron.xml +
    UBL-TR_Common_Schematron.xml + UBL-TR_Codelist.xml) .NET XslCompiledTransform
    tarafından güvenli biçimde (EnableScript=false, XmlResolver=null) çalıştırılabilen
    standart SVRL üreten XSLT 1.0 biçimine (UBL-TR_Main_Schematron.xsl) derler.
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$SchematronDir,
    [string]$OutputFile = ""
)

$ErrorActionPreference = "Stop"

$mainPath   = Join-Path $SchematronDir "UBL-TR_Main_Schematron.xml"
$commonPath = Join-Path $SchematronDir "UBL-TR_Common_Schematron.xml"
$codesPath  = Join-Path $SchematronDir "UBL-TR_Codelist.xml"

foreach ($p in @($mainPath, $commonPath, $codesPath)) {
    if (-not (Test-Path $p)) {
        throw "Gerekli GİB Schematron kaynak dosyası bulunamadı: $p"
    }
}

if ([string]::IsNullOrWhiteSpace($OutputFile)) {
    $OutputFile = Join-Path $SchematronDir "UBL-TR_Main_Schematron.xsl"
}

$schNs  = "http://purl.oclc.org/dsdl/schematron"
$xslNs  = "http://www.w3.org/1999/XSL/Transform"
$svrlNs = "http://purl.oclc.org/dsdl/svrl"
$gibNs  = "urn:gibframework:xpath"

function Load-SecureXml([string]$Path) {
    $settings = New-Object System.Xml.XmlReaderSettings
    $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
    $settings.XmlResolver = $null
    $reader = [System.Xml.XmlReader]::Create($Path, $settings)
    try {
        $doc = New-Object System.Xml.XmlDocument
        $doc.XmlResolver = $null
        $doc.Load($reader)
        return $doc
    } finally {
        $reader.Dispose()
    }
}

function Convert-XPath2ToXPath1([string]$Expr) {
    if ([string]::IsNullOrEmpty($Expr)) { return $Expr }
    $e = $Expr
    $e = [regex]::Replace($e, 'xs:date\s*\(\s*current-date\s*\(\s*\)\s*\)', 'gib:currentDateNum()')
    $e = [regex]::Replace($e, 'normalize-space\(([^)]+)\)\s+castable\s+as\s+xs:date', 'gib:isDate(normalize-space($1))')
    $e = [regex]::Replace($e, 'normalize-space\(([^)]+)\)\s+castable\s+as\s+xs:time', 'gib:isTime(normalize-space($1))')
    $e = [regex]::Replace($e, '\bxs:date\s*\(', 'gib:dateNum(')
    $e = [regex]::Replace($e, '(?<![:\w-])matches\s*\(', 'gib:matches(')
    $e = [regex]::Replace($e, '(?<![:\w-])exists\s*\(', 'gib:exists(')
    $e = [regex]::Replace($e, '(?<=\s)le(?=\s)', '<=')
    $e = [regex]::Replace($e, '([A-Za-z0-9_:\-()./]+?)/normalize-space\(([^)]+)\)', 'normalize-space($1/$2)')
    return $e
}

function Normalize-MatchPattern([string]$Context) {
    $c = $Context.Trim()
    if ($c.StartsWith("//@")) { return $c.Substring(2) }
    if ($c.StartsWith("//"))  { return $c.Substring(2) }
    return $c
}

$mainDoc   = Load-SecureXml $mainPath
$commonDoc = Load-SecureXml $commonPath
$codesDoc  = Load-SecureXml $codesPath

$supported = @{
    schema  = @('include', 'ns', 'let', 'pattern', 'rule', 'title', 'p')
    pattern = @('rule', 'let', 'title', 'p')
    rule    = @('extends', 'assert')
    assert  = @('name', 'value-of')
}
foreach ($doc in @($mainDoc, $commonDoc, $codesDoc)) {
    foreach ($node in $doc.SelectNodes("//*")) {
        if ($node.NamespaceURI -ne $schNs) { throw "Schematron dışı öğe desteklenmiyor: $($node.Name)" }
        $parent = $node.ParentNode
        if ($parent.NodeType -ne 'Element') { continue }
        if (-not $supported.ContainsKey($parent.LocalName) -or $supported[$parent.LocalName] -notcontains $node.LocalName) {
            throw "Desteklenmeyen Schematron yapısı: $($parent.LocalName)/$($node.LocalName)"
        }
        if ($node.LocalName -eq 'pattern' -and ($node.HasAttribute('is-a') -or $node.GetAttribute('abstract') -eq 'true')) {
            throw "Soyut Schematron deseni desteklenmiyor: $($node.GetAttribute('id'))"
        }
    }
}
foreach ($rule in $mainDoc.SelectNodes("//*[local-name()='pattern']/*[local-name()='let']")) {
    throw "Desen içi Schematron değişkeni desteklenmiyor: $($rule.GetAttribute('name'))"
}
if ($mainDoc.DocumentElement.GetAttribute('queryBinding') -notin @('', 'xslt', 'xslt2')) {
    throw "Desteklenmeyen queryBinding: $($mainDoc.DocumentElement.GetAttribute('queryBinding'))"
}

$namespaces = [ordered]@{}
foreach ($node in $mainDoc.DocumentElement.ChildNodes) {
    if ($node.NodeType -eq "Element" -and $node.LocalName -eq "ns") {
        $p = $node.GetAttribute("prefix")
        $u = $node.GetAttribute("uri")
        if ($p -and $u) { $namespaces[$p] = $u }
    }
}

$codeVars = [System.Collections.Generic.List[object]]::new()
foreach ($node in $codesDoc.SelectNodes("//*[local-name()='let']")) {
    $codeVars.Add([pscustomobject]@{
        Name  = $node.GetAttribute("name")
        Value = $node.GetAttribute("value")
    })
}

$mainVars = [System.Collections.Generic.List[object]]::new()
foreach ($node in $mainDoc.DocumentElement.ChildNodes) {
    if ($node.NodeType -eq "Element" -and $node.LocalName -eq "let") {
        $mainVars.Add([pscustomobject]@{
            Name  = $node.GetAttribute("name")
            Value = $node.GetAttribute("value")
        })
    }
}

$abstractRules = @{}
foreach ($node in $commonDoc.SelectNodes("//*[local-name()='rule' and @abstract='true']")) {
    $id = $node.GetAttribute("id")
    if ($id) { $abstractRules[$id] = $node }
}

$patterns = [System.Collections.Generic.List[object]]::new()
$standaloneIdx = 0
foreach ($node in $mainDoc.DocumentElement.ChildNodes) {
    if ($node.NodeType -ne "Element") { continue }
    if ($node.LocalName -eq "pattern") {
        $patternId = $node.GetAttribute("id")
        if (-not $patternId) { $patternId = "pattern_" + $patterns.Count }
        $rules = [System.Collections.Generic.List[object]]::new()
        foreach ($r in $node.ChildNodes) {
            if ($r.NodeType -eq "Element" -and $r.LocalName -eq "rule") {
                $rules.Add($r)
            }
        }
        $patterns.Add([pscustomobject]@{ Id = $patternId; Rules = $rules })
    }
    elseif ($node.LocalName -eq "rule") {
        $standaloneIdx++
        $rules = [System.Collections.Generic.List[object]]::new()
        $rules.Add($node)
        $patterns.Add([pscustomobject]@{ Id = "general_$standaloneIdx"; Rules = $rules })
    }
}

$ws = New-Object System.Xml.XmlWriterSettings
$ws.Indent = $true
$ws.Encoding = New-Object System.Text.UTF8Encoding($false)

$totalRules = 0
$totalAsserts = 0

$writer = [System.Xml.XmlWriter]::Create($OutputFile, $ws)
try {
    $writer.WriteStartDocument()
    $writer.WriteStartElement("xsl", "stylesheet", $xslNs)
    $writer.WriteAttributeString("version", "1.0")
    $writer.WriteAttributeString("xmlns", "svrl", $null, $svrlNs)
    $writer.WriteAttributeString("xmlns", "gib", $null, $gibNs)
    foreach ($kv in $namespaces.GetEnumerator()) {
        $writer.WriteAttributeString("xmlns", $kv.Key, $null, $kv.Value)
    }
    $excludeList = (@("gib") + @($namespaces.Keys)) -join " "
    $writer.WriteAttributeString("exclude-result-prefixes", $excludeList)

    $writer.WriteStartElement("xsl", "output", $xslNs)
    $writer.WriteAttributeString("method", "xml")
    $writer.WriteAttributeString("encoding", "UTF-8")
    $writer.WriteAttributeString("indent", "yes")
    $writer.WriteEndElement()

    $writer.WriteStartElement("xsl", "param", $xslNs)
    $writer.WriteAttributeString("name", "type")
    $writer.WriteAttributeString("select", "'efatura'")
    $writer.WriteEndElement()

    foreach ($v in $codeVars) {
        $writer.WriteStartElement("xsl", "variable", $xslNs)
        $writer.WriteAttributeString("name", $v.Name)
        $writer.WriteAttributeString("select", (Convert-XPath2ToXPath1 $v.Value))
        $writer.WriteEndElement()
    }
    foreach ($v in $mainVars) {
        if ($v.Name -eq "type") { continue }
        $writer.WriteStartElement("xsl", "variable", $xslNs)
        $writer.WriteAttributeString("name", $v.Name)
        $writer.WriteAttributeString("select", (Convert-XPath2ToXPath1 $v.Value))
        $writer.WriteEndElement()
    }

    $writer.WriteStartElement("xsl", "template", $xslNs)
    $writer.WriteAttributeString("match", "/")
    $writer.WriteStartElement("svrl", "schematron-output", $svrlNs)
    $writer.WriteAttributeString("title", "GIB UBL-TR 1.2.1 Official Schematron")
    $writer.WriteAttributeString("schemaVersion", "UBL-TR-1.2.1")
    for ($i = 0; $i -lt $patterns.Count; $i++) {
        $p = $patterns[$i]
        $mode = "M$i"
        $writer.WriteStartElement("svrl", "active-pattern", $svrlNs)
        $writer.WriteAttributeString("id", $p.Id)
        $writer.WriteEndElement()
        $writer.WriteStartElement("xsl", "apply-templates", $xslNs)
        $writer.WriteAttributeString("select", "/")
        $writer.WriteAttributeString("mode", $mode)
        $writer.WriteEndElement()
    }
    $writer.WriteEndElement()
    $writer.WriteEndElement()

    for ($i = 0; $i -lt $patterns.Count; $i++) {
        $p = $patterns[$i]
        $mode = "M$i"

        # ISO Schematron: bir düğüm için desendeki yalnız ilk eşleşen kural çalışır. Aynı context ikinci kez
        # yazılmışsa (GİB'de TaxAmount) sonraki kural hiçbir zaman ateşlenmez; birleştirmek anlamı değiştirir.
        $byContext = [ordered]@{}
        foreach ($r in $p.Rules) {
            $ctx = Normalize-MatchPattern ($r.GetAttribute("context"))
            if ($byContext.Contains($ctx)) { continue }
            $byContext[$ctx] = [System.Collections.Generic.List[object]]::new()
            foreach ($ch in $r.ChildNodes) {
                if ($ch.NodeType -ne "Element") { continue }
                if ($ch.LocalName -eq "extends") {
                    $refId = $ch.GetAttribute("rule")
                    if (-not $abstractRules.ContainsKey($refId)) {
                        throw "Bilinmeyen soyut Schematron kuralı: $refId (pattern=$($p.Id), context=$ctx)"
                    }
                    foreach ($a in $abstractRules[$refId].ChildNodes) {
                        if ($a.NodeType -eq "Element" -and $a.LocalName -eq "assert") {
                            $byContext[$ctx].Add([pscustomobject]@{ RuleId = $refId; Assert = $a })
                        }
                    }
                }
                elseif ($ch.LocalName -eq "assert") {
                    $byContext[$ctx].Add([pscustomobject]@{ RuleId = $p.Id; Assert = $ch })
                }
            }
        }

        $prio = 1000
        foreach ($kv in $byContext.GetEnumerator()) {
            $ctx = $kv.Key
            $items = $kv.Value
            $totalRules++

            $writer.WriteStartElement("xsl", "template", $xslNs)
            $writer.WriteAttributeString("match", $ctx)
            $writer.WriteAttributeString("priority", $prio.ToString())
            $writer.WriteAttributeString("mode", $mode)
            $prio--

            foreach ($item in $items) {
                $totalAsserts++
                $assertNode = $item.Assert
                $rawTest = $assertNode.GetAttribute("test")
                $testExpr = Convert-XPath2ToXPath1 $rawTest

                $writer.WriteStartElement("xsl", "choose", $xslNs)
                $writer.WriteStartElement("xsl", "when", $xslNs)
                $writer.WriteAttributeString("test", $testExpr)
                $writer.WriteEndElement()
                $writer.WriteStartElement("xsl", "otherwise", $xslNs)
                $writer.WriteStartElement("svrl", "failed-assert", $svrlNs)
                $writer.WriteAttributeString("id", $item.RuleId)
                $writer.WriteAttributeString("pattern", $p.Id)
                $writer.WriteAttributeString("location", "{gib:path(.)}")
                $writer.WriteAttributeString("test", $rawTest.Replace("{", "{{").Replace("}", "}}"))
                $writer.WriteStartElement("svrl", "text", $svrlNs)
                foreach ($child in $assertNode.ChildNodes) {
                    if ($child.NodeType -eq "Text" -or $child.NodeType -eq "CDATA" -or $child.NodeType -eq "Whitespace") {
                        $writer.WriteString($child.Value)
                    }
                    elseif ($child.NodeType -eq "Element" -and $child.LocalName -eq "name") {
                        $writer.WriteStartElement("xsl", "value-of", $xslNs)
                        $writer.WriteAttributeString("select", "name()")
                        $writer.WriteEndElement()
                    }
                    elseif ($child.NodeType -eq "Element" -and $child.LocalName -eq "value-of") {
                        $sel = Convert-XPath2ToXPath1 ($child.GetAttribute("select"))
                        $writer.WriteStartElement("xsl", "value-of", $xslNs)
                        $writer.WriteAttributeString("select", $sel)
                        $writer.WriteEndElement()
                    }
                }
                $writer.WriteEndElement()
                $writer.WriteEndElement()
                $writer.WriteEndElement()
                $writer.WriteEndElement()
            }

            $writer.WriteStartElement("xsl", "apply-templates", $xslNs)
            $writer.WriteAttributeString("select", "@*|node()")
            $writer.WriteAttributeString("mode", $mode)
            $writer.WriteEndElement()

            $writer.WriteEndElement()
        }

        $writer.WriteStartElement("xsl", "template", $xslNs)
        $writer.WriteAttributeString("match", "/|*")
        $writer.WriteAttributeString("priority", "-1")
        $writer.WriteAttributeString("mode", $mode)
        $writer.WriteStartElement("xsl", "apply-templates", $xslNs)
        $writer.WriteAttributeString("select", "@*|node()")
        $writer.WriteAttributeString("mode", $mode)
        $writer.WriteEndElement()
        $writer.WriteEndElement()

        $writer.WriteStartElement("xsl", "template", $xslNs)
        $writer.WriteAttributeString("match", "@*|text()|comment()|processing-instruction()")
        $writer.WriteAttributeString("priority", "-1")
        $writer.WriteAttributeString("mode", $mode)
        $writer.WriteEndElement()
    }

    $writer.WriteEndElement()
    $writer.WriteEndDocument()
}
finally {
    $writer.Dispose()
}

$verifySettings = New-Object System.Xml.XmlReaderSettings
$verifySettings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
$verifySettings.XmlResolver = $null
$vr = [System.Xml.XmlReader]::Create($OutputFile, $verifySettings)
try {
    $xslt = New-Object System.Xml.Xsl.XslCompiledTransform
    $xslt.Load($vr, [System.Xml.Xsl.XsltSettings]::Default, $null)
} finally {
    $vr.Dispose()
}

$hash = (Get-FileHash $OutputFile -Algorithm SHA256).Hash
[pscustomobject]@{
    OutputFile   = $OutputFile
    Sha256       = $hash
    PatternCount = $patterns.Count
    RuleCount    = $totalRules
    AssertCount  = $totalAsserts
}
