#Requires -Version 7.4
# Optional integration with a built sibling SweetPotato-Fireworks project and Java 21.
param([string]$Fireworks = "$PSScriptRoot/../../SweetPotato-Fireworks", [string]$Example)
$ErrorActionPreference = 'Stop'
$work = [IO.Directory]::CreateTempSubdirectory('spfw-check-')
try {
    function Get-FireworksJar([string]$part) {
        $libs = Get-ChildItem "$Fireworks/fireworks-$part/build/libs/*.jar" |
            Where-Object Name -NotMatch 'sources|javadoc' | Sort-Object LastWriteTime -Descending
        if (!$libs) { throw "Build fireworks-$part first." }
        return ($libs | Select-Object -First 1).FullName
    }
    if (!$Example) {
        $Example = "$work/festival-star.spfw"
        dotnet run --project "$PSScriptRoot/Updates.Tests.csproj" -c Release -- --spfw-example $Example
        if ($LASTEXITCODE) { throw 'Export failed' }
    }
    $cli = Get-FireworksJar cli
    java -jar $cli validate $Example
    if ($LASTEXITCODE) { throw 'CLI rejected the definition' }
    java -jar $cli convert $Example --out "$work/binary.spfw" --format binary
    if ($LASTEXITCODE) { throw 'Canonical conversion failed' }
    java -jar $cli validate "$work/binary.spfw"
    if ($LASTEXITCODE) { throw 'Canonical validation failed' }
    @'
import java.nio.file.*;
import java.util.Arrays;
import com.sweetpotato.fireworks.core.io.*;
import com.sweetpotato.fireworks.core.compiler.*;
import com.sweetpotato.fireworks.core.animation.*;
class Check {
    public static void main(String[] args) throws Exception {
        var def = DefinitionJson.decode(Files.readString(Path.of(args[0])));
        if (!Arrays.equals(DefinitionCodec.encodeCanonical(def), Files.readAllBytes(Path.of(args[1]))))
            throw new AssertionError("Canonical mismatch");
        var show = GeometryCompiler.compile(def, 43L, CancellationToken.none());
        if (def.totalDurationTicks() != 64 || def.launch().durationTicks() != 24)
            throw new AssertionError("Timing mismatch");
        double[] max = {0,0,0};
        for (int tick = 0; tick < 64; tick++) {
            int[] count = {0};
            for (var stage : show.stages())
                TimelineSampler.sample(stage, tick + .5, (index,x,y,z,size,rgba) -> {
                    if (!Double.isFinite(x+y+z) || size <= 0 || (rgba & 255) == 0)
                        throw new AssertionError("Invalid particle");
                    max[0] = Math.max(max[0], Math.abs(x));
                    max[1] = Math.max(max[1], y);
                    max[2] = Math.max(max[2], Math.abs(z));
                    count[0]++;
                });
            if (count[0] == 0) throw new AssertionError("Missing particles at " + tick);
        }
        if (max[0] < 4 || max[1] < 10 || max[2] < 2) throw new AssertionError("XYZ mismatch");
        System.out.println("PASS SPFW v1, 64 ticks, XYZ extents " + Arrays.toString(max));
    }
}
'@ | Set-Content "$work/Check.java" -Encoding utf8NoBOM
    java -cp (Get-FireworksJar core) "$work/Check.java" $Example "$work/binary.spfw"
    if ($LASTEXITCODE) { throw 'Core compiler or timeline rejected export' }
} finally {
    if ($work.Name -like 'spfw-check-*' -and $work.Parent.FullName -eq [IO.Path]::GetTempPath().TrimEnd('\','/')) {
        Remove-Item -LiteralPath $work.FullName -Recurse -Force
    }
}
