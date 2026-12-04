// Load the shipped assembly, not rebuilt product sources. Output stays outside dist.
using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Threading;

public static class PackageExport
{
    public static int Main(string[] args)
    {
        try {
            string package = Path.GetFullPath(args[0]);
            string output = Path.GetFullPath(args[1]);
            if (output.StartsWith(package + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Verification output must be outside package");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var assembly = Assembly.LoadFrom(Path.Combine(package, "Trio.exe"));
            var field = assembly.GetType("Trio.CutField", true);
            var load = field.GetMethod("Load", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            object project = load.Invoke(null, new object[] { Path.Combine(package, "fields", "cut-layers.trio") });
            foreach (object asset in (IEnumerable)project.GetType().GetField("Assets").GetValue(project)) {
                string path = Path.GetFullPath((string)asset.GetType().GetField("Path").GetValue(asset));
                if (!path.StartsWith(package + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                    throw new Exception("Packaged field asset does not resolve inside package: " + path);
            }
            var mediaType = assembly.GetType("Trio.CutMedia", true);
            object media = Activator.CreateInstance(mediaType);
            try { mediaType.GetMethod("Export").Invoke(media, new object[] { project, output, null, CancellationToken.None }); }
            finally { ((IDisposable)media).Dispose(); }
            Console.WriteLine("PASS shipped assembly exported packaged cut-layers; independent decode required: " + output);
            return 0;
        } catch (Exception e) {
            while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
            Console.WriteLine("FAIL packaged export: " + e); return 1;
        }
    }
}
