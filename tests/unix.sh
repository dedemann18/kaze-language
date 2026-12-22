#!/usr/bin/env bash
set -euo pipefail
app="$1"
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
export KAZE_HOME="$work/pkg"
"$app" tests/smoke.kz
"$app" examples/prime-test.kaze | grep -qx '29'
printf 'fn addOne(n) { return n+1 }\n' > "$work/room helper.kz"
cat > "$work/main.kz" <<'KAZE'
+ "room helper.kz"
input x "Enter number: "
assert addOne(x) is 42
assert len("ș🌪") is 2
print "OK" endl
KAZE
printf '41\n' | "$app" "$work/main.kz" | grep -q 'OK'
if [[ "$RUNNER_OS" == Linux ]]; then
  printf 'fn upperName() { return 1 }\n' > "$work/Thing.kz"
  printf 'fn lowerName() { return 2 }\n' > "$work/thing.kz"
  printf '+ "Thing.kz"\n+ "thing.kz"\nassert upperName()+lowerName() is 3\n' > "$work/case.kz"
  "$app" "$work/case.kz"
fi
if [[ -f tests/optional.kz ]]; then
  if "$app" --check tests/optional.kz; then exit 1; fi
  test "$("$app" --libraries | grep -c '|')" = 1
else
  cat > "$work/io.kz" <<'KAZE'
+ files database json testing
writeFile("notes.txt","hello")
writeFile("notes.txt","Kaze")
expect(readFile("notes.txt"),"Kaze")
executeSql("test.db","create table books(title text)",[])
executeSql("test.db","insert into books values(?)",["Breeze"])
set rows querySql("test.db","select * from books",[])
expect(fromJson(toJson(rows))[0].title,"Breeze")
KAZE
  "$app" "$work/io.kz"
  test -s "$work/test.db"
  node tests/requests.js "$app"
fi

