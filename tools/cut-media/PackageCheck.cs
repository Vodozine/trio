using System;
using System.IO;
using System.Linq;
using Trio;

// Packaging preflight: deliberate unmet promises remain allowed, missing sources do not.
class CutPackageCheck
{
    static int Main(string[] args)
    {
        try
        {
            using (var media = new CutMedia())
            foreach (string path in Directory.GetFiles(Path.Combine(args[0], "fields"), "cut*.trio"))
            {
                CutProject p = CutField.Load(path);
                foreach (CutCheck check in CutModel.Validate(p))
                    if ((check.State == "unmet" || check.State == "unsupported") && !check.Name.StartsWith("promise") && !check.Name.StartsWith("result:")) throw new Exception(Path.GetFileName(path) + ": " + check.Name + ": " + check.Detail);
                foreach (CutClip c in p.Clips)
                {
                    CutTrack track = p.Tracks.First(t => t.Id == c.TrackId);
                    if (track.Kind == "title") continue;
                    CutAsset a = p.Assets.First(x => x.Id == c.AssetId);
                    CutProbe probe = media.Probe(a.Path);
                    double end = (double)checked(c.In + c.Length) * p.FpsDen / p.FpsNum;
                    if (a.Kind != "image" && probe.DurationSeconds > 0 && end > probe.DurationSeconds + (double)p.FpsDen / p.FpsNum)
                        throw new Exception(Path.GetFileName(path) + ": clip " + c.Id + " requests " + end + " seconds from " + probe.DurationSeconds + "-second " + a.Path);
                }
                Console.WriteLine("PASS package media paths/ranges: " + Path.GetFileName(path));
            }
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine("FAIL package media preflight: " + e.Message); return 1; }
    }
}
