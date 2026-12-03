// Bundles the runtime's files of a published browser app (src/FellowshipAnalyzer/FellowshipAnalyzer) into one file:
//
//     <wwwroot>/_framework/fellowshipanalyzer.<SHA-256 of the file>.tar.gz
//
// The bundle is a gzipped ustar of every file under _framework the .NET runtime takes as bytes: the assemblies, the
// native runtime and the ICU data, each under its path there. The runtime's scripts stay files, since the runtime
// imports them by address. The bundled files and their compressed copies are deleted, and index.html's fa-bundle meta
// gets the bundle's address. wwwroot/js/splash.js loads the runtime from it (wwwroot/js/bundle.js).
//
//     dotnet publish src/FellowshipAnalyzer/FellowshipAnalyzer -c Release -o publish/static
//     dotnet run src/FellowshipAnalyzer.Tools/bundle-browser-app.cs -- publish/static/wwwroot
#:property PublishAot=false
#:property TargetFramework=net10.0

using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;

if (args.Length != 1) throw new ArgumentException("Usage: dotnet run src/FellowshipAnalyzer.Tools/bundle-browser-app.cs -- <the publish's wwwroot>");
string site = Path.GetFullPath(args[0]);
string framework = Path.Combine(site, "_framework");
string indexPath = Path.Combine(site, "index.html");

const string EmptyMeta = "<meta name=\"fa-bundle\" content=\"\" />";
string index = File.ReadAllText(indexPath);
if (!index.Contains(EmptyMeta, StringComparison.Ordinal))
    throw new InvalidOperationException($"{indexPath} has no empty fa-bundle meta: the folder has a bundle already, or is not the browser app's.");

string[] files = [.. Directory.EnumerateFiles(framework, "*", SearchOption.AllDirectories)
    .Where(f => Path.GetExtension(f) is not (".js" or ".br" or ".gz"))
    .Order(StringComparer.Ordinal)];
if (files.Length == 0) throw new InvalidOperationException($"{framework} has no runtime files to bundle.");

using var bundle = new MemoryStream();
using (var gzip = new GZipStream(bundle, CompressionLevel.SmallestSize, leaveOpen: true))
using (var tar = new TarWriter(gzip, TarEntryFormat.Ustar))
{
    foreach (string file in files)
    {
        using var data = File.OpenRead(file);
        tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, Path.GetRelativePath(framework, file).Replace('\\', '/'))
        {
            DataStream = data,
            ModificationTime = DateTimeOffset.UnixEpoch,
        });
    }
}

byte[] bytes = bundle.ToArray();
string name = $"fellowshipanalyzer.{Convert.ToHexStringLower(SHA256.HashData(bytes))}.tar.gz";
File.WriteAllBytes(Path.Combine(framework, name), bytes);

long raw = 0;
foreach (string file in files)
{
    raw += new FileInfo(file).Length;
    File.Delete(file);
    File.Delete(file + ".br");
    File.Delete(file + ".gz");
}

File.WriteAllText(indexPath, index.Replace(EmptyMeta, $"<meta name=\"fa-bundle\" content=\"_framework/{name}\" />", StringComparison.Ordinal));
File.Delete(indexPath + ".br");
File.Delete(indexPath + ".gz");

Console.WriteLine($"_framework/{name}: {files.Length} files, {raw:N0} bytes as {bytes.Length:N0}");
