$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
$sources=Get-ChildItem src/*.cs
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize+ /out:kaze-language.exe /resource:src\libraries.txt,libraries.txt /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:src\System.Numerics.Vectors.dll /resource:src\System.Numerics.Vectors.dll,System.Numerics.Vectors.dll $sources.FullName
if($LASTEXITCODE){throw 'Build failed'}
} finally {Pop-Location}
