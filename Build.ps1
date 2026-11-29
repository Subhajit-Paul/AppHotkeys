param([string]$OutputDirectory = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (!(Test-Path -LiteralPath $compiler)) {
    throw 'The Windows .NET Framework C# compiler was not found.'
}
$source = Join-Path $PSScriptRoot 'AppHotkeys.cs'
[IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null
$output = Join-Path $OutputDirectory 'Windows Quick Launch.exe'
& $compiler /nologo /target:winexe "/win32manifest:$PSScriptRoot\app.manifest" "/win32icon:$PSScriptRoot\logo.ico" /optimize+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/out:$output" $source (Join-Path $PSScriptRoot 'Features.cs') (Join-Path $PSScriptRoot 'Library.cs')
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE." }
