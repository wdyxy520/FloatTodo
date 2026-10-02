using FloatTodo.Core.Models;

namespace FloatTodo.Core.Services;

public enum FeatureGuideFeature { NewMemo, ArchiveTabs, DesktopPreview }

public sealed record FeatureGuideStep(string Id, FeatureGuideFeature Feature, bool ShowOnUpgrade);

public static class FeatureGuideService
{
    // IDs describe a feature revision, not the app version. Add a new ID with
    // ShowOnUpgrade=true when introducing/changing a feature, so ordinary version
    // bumps do not replay onboarding. Existing users only see changed features.
    public static IReadOnlyList<FeatureGuideStep> Steps { get; } = Array.AsReadOnly<FeatureGuideStep>(
    [
        new("new-memo-v1", FeatureGuideFeature.NewMemo, false),
        new("archive-tabs-v1", FeatureGuideFeature.ArchiveTabs, true),
        new("desktop-preview-v1", FeatureGuideFeature.DesktopPreview, false)
    ]);

    public static IReadOnlyList<FeatureGuideStep> GetPendingSteps(FeatureGuideSettings settings, bool isFirstRun)
    {
        var introduction = isFirstRun || settings.IsIntroductionInProgress;
        return Steps.Where(step => (introduction || step.ShowOnUpgrade)
            && !settings.SeenFeatureIds.Contains(step.Id, StringComparer.Ordinal)).ToArray();
    }

    public static void MarkSeen(FeatureGuideSettings settings, FeatureGuideStep step)
    {
        if (!settings.SeenFeatureIds.Contains(step.Id, StringComparer.Ordinal))
            settings.SeenFeatureIds.Add(step.Id);
    }

    public static void Complete(FeatureGuideSettings settings, IEnumerable<FeatureGuideStep> steps)
    {
        foreach (var step in steps) MarkSeen(settings, step);
        settings.IsIntroductionInProgress = false;
    }
}
