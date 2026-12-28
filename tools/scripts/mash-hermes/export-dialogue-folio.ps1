# Local personal acceptance build only. Export the two visible pass/seal sprites,
# never the reference pages, example attachments, or full illustration sheets.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ReferenceZip,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase,System.IO.Compression.FileSystem
$source = [IO.File]::OpenRead((Resolve-Path -LiteralPath $ReferenceZip).Path)
try {
    if ((Get-FileHash -InputStream $source).Hash -ne 'F7C619C4EC4145F9C19FE575BDEF202732D1B877BD81FDBC2E5D52C357F4E847') {
        throw 'Unexpected Dialogue F+ reference archive.'
    }
    $source.Position = 0
    $zip = [IO.Compression.ZipArchive]::new($source, [IO.Compression.ZipArchiveMode]::Read)
    if (Test-Path -LiteralPath $Destination) { throw 'Use a fresh artwork directory.' }
    $folder = [IO.Directory]::CreateDirectory($Destination).FullName
    function Export-FolioPass($Theme, $Top, $Outline, $X, $Y, $Radius) {
        $stream = $zip.GetEntry("Dialogue-Fplus/prototype-r1/folio/$Theme.png").Open()
        try {
            $decoder = [Windows.Media.Imaging.PngBitmapDecoder]::new($stream, 'PreservePixelFormat', 'OnLoad')
            $frame = $decoder.Frames[0]
            if ($frame.PixelWidth -ne 1448 -or $frame.PixelHeight -ne 1086) { throw 'Unexpected sprite size.' }
            $mask = [Windows.Media.GeometryGroup]::new()
            $mask.FillRule = 'Nonzero'
            $mask.Children.Add([Windows.Media.Geometry]::Parse($Outline))
            $mask.Children.Add([Windows.Media.EllipseGeometry]::new([Windows.Point]::new($X,$Y),$Radius,$Radius))
            $visual = [Windows.Media.DrawingVisual]::new()
            $ctx = $visual.RenderOpen()
            $ctx.PushTransform([Windows.Media.TranslateTransform]::new(-192,-$Top))
            $ctx.PushClip($mask)
            $ctx.DrawImage($frame,[Windows.Rect]::new(0,0,1448,1086))
            $ctx.Close()
            $target = [Windows.Media.Imaging.RenderTargetBitmap]::new(524,320,96,96,[Windows.Media.PixelFormats]::Pbgra32)
            $target.Render($visual)
            $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
            $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($target))
            $output = [IO.File]::Open((Join-Path $folder "pass-$Theme.png"),'CreateNew')
            try { $encoder.Save($output) } finally { $output.Dispose() }
        } finally { $stream.Dispose() }
    }
    Export-FolioPass day 274 'M202 353 Q199 334 219 331 L603 282 Q625 278 629 298 L657 490 Q661 510 640 513 L249 566 Q230 568 227 548Z' 630 506 84
    Export-FolioPass night 251 'M207 333 Q205 316 222 313 L591 258 Q610 255 613 273 L645 453 Q648 471 629 474 L259 531 Q240 534 237 515Z' 610 479 78
    [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('Dialogue-Fplus/prototype-r1/folio/enclosed.svg'),
        (Join-Path $folder 'enclosed.svg'))
} finally {
    if ($zip) { $zip.Dispose() }
    $source.Dispose()
}
