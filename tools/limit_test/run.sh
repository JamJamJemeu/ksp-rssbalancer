#!/bin/bash
# kompilacja testu z logiką ogranicznika (bez Unity, csc z SDK .NET 8) i uruchomienie; argument: dziennik CSV lotu do odtworzenia
set -e
D=$(cd "$(dirname "$0")" && pwd); R=$(cd "$D/../.." && pwd); W=/tmp/limit_test; mkdir -p $W
REF=$(ls -d /usr/lib/dotnet/packs/Microsoft.NETCore.App.Ref/*/ref/net8.0 | tail -1)
VER=$(ls /usr/lib/dotnet/shared/Microsoft.NETCore.App/ | tail -1)
dotnet /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll -nologo -noconfig -nostdlib+ -langversion:latest -nowarn:CS8632 $(for f in $REF/*.dll; do echo "-r:$f"; done) -out:$W/t.dll "$R/Program/SpeedLimitLogic.cs" "$D/Test.cs"
echo "{\"runtimeOptions\":{\"tfm\":\"net8.0\",\"framework\":{\"name\":\"Microsoft.NETCore.App\",\"version\":\"$VER\"}}}" > $W/t.runtimeconfig.json
dotnet $W/t.dll "$@"
