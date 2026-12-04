using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace Trio
{
    // Per-field adapter: never put this stateful species in SpeciesHost's static catalog.
    sealed class CutSpecies : ISpecies
    {
        readonly CutProject project;
        readonly HashSet<Intention> parsed;
        public string Name { get { return "cut"; } }
        public CutSpecies(List<Intention> field, string sourcePath)
        {
            if (string.IsNullOrEmpty(sourcePath))
                throw new FormatException("cut needs the original field file path to resolve its media. Open a saved .trio field.");
            project = CutField.Load(sourcePath);
            parsed = new HashSet<Intention>(field);
        }
        public static bool IsCut(List<Intention> field)
        {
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
        public Control Build() { return new CutPanel(CutModel.Clone(project)); }
    }
}
