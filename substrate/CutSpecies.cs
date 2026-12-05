using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace Trio
{
    // Per-field adapter: never put this stateful species in SpeciesHost's static catalog.
    sealed class CutSpecies : ISpecies
    {
        readonly CutProject project;
        readonly HashSet<Intention> parsed;
        readonly CutProse prose;         // non-null when the field is told in prose (CutProse.cs)
        readonly string path;
        public CutProse Prose { get { return prose; } }
        public string Name { get { return "cut"; } }
        public CutSpecies(List<Intention> field, string sourcePath)
        {
            if (string.IsNullOrEmpty(sourcePath))
                throw new FormatException("cut needs the original field file path to resolve its media. Open a saved .trio field.");
            path = Path.GetFullPath(sourcePath);
            if (CutWords.Begins(field))
            {
                prose = new CutProse(field, Path.GetDirectoryName(Path.GetFullPath(sourcePath)));
                project = prose.Project;
                parsed = new HashSet<Intention>();
                foreach (var it in field) if (prose.Holds(it)) parsed.Add(it);
                return;
            }
            project = CutField.Load(sourcePath);
            parsed = new HashSet<Intention>(field);
        }
        public static bool IsCut(List<Intention> field)
        {
            if (CutWords.Begins(field)) return true;
            foreach (Intention intention in field)
            {
                if (SpeciesBase.Outside(intention)) continue;
                string clause = (intention.That ?? "").Trim();
                if (string.Equals(clause, "cut", StringComparison.OrdinalIgnoreCase) ||
                    (clause.Length > 3 && clause.StartsWith("cut", StringComparison.OrdinalIgnoreCase) && char.IsWhiteSpace(clause[3]))) return true;
            }
            return false;
        }
        public bool Claims(List<Intention> field) { return IsCut(field); }
        // This means parsed vocabulary, never an assertion that an output result holds.
        public bool Holds(Intention intention) { return parsed.Contains(intention) && !SpeciesBase.Outside(intention); }
        // A field that keeps itself is the place its state is frozen back into.
        // A copy's result is a duplicate: made once, when the field is shown (never by --check),
        // and never written over.
        public List<string> Duplicate() { return prose == null ? new List<string>() : CutProse.Duplicate(project); }
        public Control Build()
        {
            return new CutPanel(CutModel.Clone(project), project.Kept != null && project.Kept.Keeping != null ? path : null);
        }
    }
}
