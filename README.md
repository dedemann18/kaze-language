# Kaze 1.0.0 - Tempest

[Downloads](https://github.com/dedemann18/kaze-language/releases/tag/v1.0.0) · [Kaze Language](https://github.com/dedemann18/kaze-language) · [Kaze Core](https://github.com/dedemann18/kaze-core) · [Kaze IDE](https://github.com/dedemann18/kaze-ide)

Kaze is a programming language for people learning to read and write code.

~~~kaze
fn twice(n) {
    return n * 2
}

input n "Pick a number: "
print "Double is {twice(n)}" endl
~~~

## KAZE Language · Full distribution

The full Windows build contains all 46 library groups, including the core group, with 264 documented signatures. See [the catalog](src/libraries.txt) and [function reference](src/help.txt). See [third-party notices](src/ThirdParty.txt). The portable CLI offers [a subset](src/portable.txt) without Windows GUI, audio, image, chart, or clipboard bindings.

SQLite uses the OS SQLite 3 library (libsqlite3.so.0 on Linux). Run --libraries to inspect the installed catalog.

### Linux and macOS

Extract the matching .tar.gz for your platform and CPU. Run ./kaze-language --version inside the extracted folder. The CLI includes the .NET runtime. For Linux use a glibc distribution with ICU installed. On macOS builds are for Intel and Apple silicon. These builds are not notarized. You can also build locally with the .NET 8 SDK and bash scripts/package.sh followed by linux-x64, linux-arm64, osx-x64 or osx-arm64. Use the Windows version for native desktop features.

### Build and test

From the repository root on Windows with .NET Framework 4.8 and PowerShell, run

~~~powershell
./build.ps1
./kaze-language.exe tests/smoke.kz
./kaze-language.exe examples/prime-test.kaze
./kaze-language.exe --libraries
~~~

For the portable command line on Windows, Linux or macOS with the .NET 8 SDK, run the following. Platform CI is configured. See the Actions tab for platform test results.

~~~sh
dotnet run -c Release -- tests/smoke.kz
~~~

Use --check file.kz to validate a script. Only run trusted code. The install, update, packages and publish commands work with single-file packages from a local path or a trusted shared folder set with KAZE_REGISTRY. KAZE_HOME sets the base directory for packages. Updates retain a backup.

[Language specification](SPEC.md) · [Examples](examples) · [MIT](LICENSE)

## Release names

Kaze uses `major.minor.bugfix - major version name`. Every 1.x release is called **Tempest**.

- A small fix takes 1.0.0 to **1.0.1 - Tempest**.
- An important feature or a serious bug fix takes 1.0.0 to **1.1.0 - Tempest**. The bugfix number starts over at zero.
- A new major version starts at **2.0.0** with a new name.

Documentation edits alone leave the version unchanged.
