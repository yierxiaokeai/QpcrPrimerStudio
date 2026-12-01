namespace QpcrPrimerStudio.Core;

public static class ReferenceDatabaseBinding
{
    // Explicitly bound custom databases are independent of automatic reference discovery.
    public static (List<DatabaseManifest> Databases, List<string> Warnings) Match(
        ReferenceWorkspace reference, IEnumerable<DatabaseManifest> manifests)
    {
        var found = manifests.ToList(); var bound = new List<DatabaseManifest>(); var warnings = new List<string>();
        foreach (var (role, kind) in new[] { ("Transcriptome", "转录本"), ("Genome", "基因组") })
        {
            var asset = reference.Assets.SingleOrDefault(a => a.Role == role);
            if (asset is null) continue;
            var matches = found.Where(db => db.Kind == kind && !string.IsNullOrWhiteSpace(asset.Sha256) &&
                string.Equals(db.SourceSha256, asset.Sha256, StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
            if (matches.Count == 1) bound.Add(matches[0]);
            else warnings.Add(matches.Count == 0 ? $"未找到来源匹配的{kind}库" : $"有多个来源匹配的{kind}库");
        }
        return (bound, warnings);
    }
}
