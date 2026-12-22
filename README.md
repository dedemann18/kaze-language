# Kaze 1.0.1 - Tempest

[Downloads](https://github.com/dedemann18/kaze-language/releases/tag/v1.0.1) · [Kaze Language](https://github.com/dedemann18/kaze-language) · [Kaze Core](https://github.com/dedemann18/kaze-core) · [Kaze IDE](https://github.com/dedemann18/kaze-ide)

**Updating older code?** This release removes legacy syntax. [See the migration guide](https://github.com/dedemann18/kaze-language/blob/main/MIGRATION.md).

Kaze is a programming language for people learning to read and write code.

~~~kaze
fn twice(n) {
    return n * 2
}

input n "Pick a number: "
print "Double is {twice(n)}" endl
~~~

## KAZE Language · Full distribution

The full Windows build contains all 46 library groups, including the core group, with 263 documented signatures. See [the catalog](src/libraries.txt) and [function reference](src/help.txt). See [third-party notices](src/ThirdParty.txt). The portable CLI offers [a subset](src/portable.txt) without Windows GUI, audio, image, chart, or clipboard bindings.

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

## Benchmarks

Windows x64, Ryzen 7 7800X3D. **Median milliseconds, lower is faster.** The last column is sampled peak working set in MiB. Both Kaze versions were measured again on the same PC. The language version identifies the runtime, not the IDE.

| Build | Primes | Roots | List | Branch | Read | Read + search | Launch + primes | MiB |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| C++ | 1.329 | 0.372 | 0.159 | 0.137 | 0.117 | 0.115 | 27.29 | 5.8 |
| Java | 1.331 | 0.407 | 0.258 | 0.214 | 0.296 | 0.362 | 105.31 | 43.6 |
| C | 1.334 | 0.372 | 0.074 | 0.137 | 0.126 | 0.116 | 23.13 | 5.3 |
| Rust | 1.346 | 0.372 | 0.146 | 0.306 | 0.133 | 0.162 | 32.44 | 5.6 |
| C# | 1.351 | 0.372 | 0.171 | 0.246 | 0.588 | 0.760 | 48.62 | 14.9 |
| TypeScript | 1.366 | 0.370 | 0.237 | 0.289 | 0.319 | 0.293 | 96.24 | 58.0 |
| JavaScript | 1.375 | 0.367 | 0.245 | 0.288 | 0.313 | 0.316 | 69.55 | 42.5 |
| Go | 1.558 | 0.363 | 0.106 | 0.254 | 0.175 | 0.184 | 33.29 | 6.7 |
| **Language 1.0.1** | **2.031** | **0.364** | **0.183** | **0.387** | **0.524** | **1.065** | **109.04** | **25.1** |
| **Core 1.0.1** | **2.033** | **—** | **—** | **0.394** | **—** | **—** | **111.27** | **25.0** |
| Language 1.0.0 | 2.667 | 0.366 | 0.272 | 0.488 | 0.655 | 2.748 | 107.16 | 26.3 |
| Core 1.0.0 | 2.682 | — | — | 0.490 | — | — | 105.75 | 25.8 |
| PHP | 22.509 | 4.399 | 3.146 | 3.821 | 0.142 | 0.134 | 75.63 | 15.9 |
| Python | 29.077 | 8.482 | 4.831 | 6.880 | 0.285 | 0.455 | 82.97 | 13.4 |
| PowerShell | 38.277 | 255.079 | 10.756 | 10.928 | 0.697 | 0.791 | 398.25 | 124.8 |

The first six tasks use 45 measured runs each after warmup. We count primes through 50,000, sum 200,000 square roots, build and sum a list of 100,000 values, branch on remainders for 200,000 iterations, and read a 256 KiB file with and without a text search. Launch includes the process, prime calculation and exit over nine runs. Memory uses three separate prime launches. Dashes indicate libraries absent from Core.

Language 1.0.1 cut median time by 24% for primes, 33% for lists and 61% for reading and searching. Core cut prime time by 24% and branching by 20%. Starting a one-line script barely changed (Language 81.47 → 81.14 ms, Core 79.78 → 78.74 ms). Launch plus primes was slower for both new CLIs. Small differences can be noise.

In a separate test, the IDE 1.0.2 native prime export took 28.13 ms to launch and finish, compared with C++ at 27.08 ms, Rust at 32.42 ms and the Language CLI at 103.39 ms. Native compilation took 860 ms with an empty build cache and 134 ms with a cache hit. These are workload-specific measurements. JavaScript and TypeScript share Node.js.

[Reproduce the tests](https://github.com/dedemann18/kaze-ide/blob/main/benchmarks/README.md) · [CSV](https://github.com/dedemann18/kaze-ide/blob/main/benchmarks/results.csv) · [JSON](https://github.com/dedemann18/kaze-ide/blob/main/benchmarks/samples.json)
