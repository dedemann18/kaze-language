# Kaze 0.12.0 Gust

Kaze is a programming language for people learning to read and write code.

~~~kaze
fn twice(n) {
    return n * 2
}

input n "Pick a number: "
print "Double is {twice(n)}" endl
~~~

## KAZE Language · Full distribution

The full Windows build contains all 46 library groups, including the core group, with 264 documented signatures. See [the catalog](src/libraries.txt) and [function reference](src/help.txt). See [third-party notices](src/ThirdParty.txt). The portable CLI offers [a subset](src/portable.txt) without Windows GUI, audio, image, chart, clipboard or SQLite bindings.

### Build and test

From the repository root on Windows with .NET Framework 4.8 and PowerShell, run

~~~powershell
./build.ps1
./kaze-language.exe tests/smoke.kz
./kaze-language.exe examples/prime-test.kaze
./kaze-language.exe --libraries
~~~

For the portable command line on Windows, Linux or macOS with the .NET 8 SDK, run the following. Platform CI is configured. Linux and macOS results are pending.

~~~sh
dotnet run -c Release -- tests/smoke.kz
~~~

Use --check file.kz to validate a script. Only run trusted code. The install, update, packages and publish commands work with single-file packages from a local path or a trusted shared folder set with KAZE_REGISTRY. KAZE_HOME sets the base directory for packages. Updates retain a backup.

[Language specification](SPEC.md) · [Examples](examples) · [MIT](LICENSE)
