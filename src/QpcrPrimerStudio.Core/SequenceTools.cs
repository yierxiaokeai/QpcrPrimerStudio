using System.Text;
using Bio;
using Bio.Algorithms.Translation;

namespace QpcrPrimerStudio.Core;

public enum SequenceOrientation { Reverse, Complement, ReverseComplement }

public sealed record TranslationResult(string Protein, int InputBases, int TrailingBases, int Stops, int Unknowns);

public static class SequenceTools
{
    public static string Orient(string input, SequenceOrientation orientation, bool primer = false)
    {
        var dna = SequenceFiles.Normalize(input);
        if (dna.Length == 0) throw new ArgumentException("请先复制一段 DNA 序列。");
        if (primer && dna.Any(b => !"ACGT".Contains(b)))
            throw new ArgumentException("引物只允许 A、C、G、T；含歧义的序列可以粘贴到模板框。");
        return orientation switch
        {
            SequenceOrientation.Reverse => new string(dna.Reverse().ToArray()),
            SequenceOrientation.Complement => new string(SequenceFiles.ReverseComplement(dna).Reverse().ToArray()),
            SequenceOrientation.ReverseComplement => SequenceFiles.ReverseComplement(dna),
            _ => throw new ArgumentOutOfRangeException(nameof(orientation))
        };
    }

    // A frame is counted from the 5′ end of the chosen strand. Keep internal stops visible.
    public static TranslationResult Translate(string input, int frame)
    {
        if (frame == 0 || frame < -3 || frame > 3) throw new ArgumentOutOfRangeException(nameof(frame));
        var dna = SequenceFiles.Normalize(input);
        if (dna.Length == 0) throw new ArgumentException("请先输入 DNA 序列。");
        if (frame < 0) dna = SequenceFiles.ReverseComplement(dna);
        var start = Math.Abs(frame) - 1;
        var protein = new StringBuilder(dna.Length / 3);
        int stops = 0, unknowns = 0;
        var ambiguityCache = new Dictionary<(char, char, char), char>();
        for (int i = start; i + 2 < dna.Length; i += 3)
        {
            var triplet = (dna[i], dna[i + 1], dna[i + 2]);
            if (!Codons.TryLookup(Rna(triplet.Item1), Rna(triplet.Item2), Rna(triplet.Item3), out byte symbol))
            {
                if (!ambiguityCache.TryGetValue(triplet, out char resolved))
                    ambiguityCache[triplet] = resolved = Resolve(triplet);
                symbol = (byte)resolved;
            }
            var aa = (char)symbol;
            if (aa == '*') stops++;
            if (aa == 'X') unknowns++;
            protein.Append(aa);
        }
        return new(protein.ToString(), dna.Length, Math.Max(0, dna.Length - start) % 3, stops, unknowns);
    }

    private static byte Rna(char b) => (byte)(b == 'T' ? 'U' : b);

    private static char Resolve((char, char, char) codon)
    {
        static IEnumerable<byte> Bases(char b) =>
            Alphabets.AmbiguousDNA.TryGetBasicSymbols((byte)b, out var symbols) ? symbols : [(byte)b];
        char first = '\0';
        foreach (var b1 in Bases(codon.Item1))
        foreach (var b2 in Bases(codon.Item2))
        foreach (var b3 in Bases(codon.Item3))
        {
            char aa = (char)Codons.Lookup(Rna((char)b1), Rna((char)b2), Rna((char)b3));
            if (first != '\0' && first != aa) return 'X';
            first = aa;
        }
        return first;
    }
}
