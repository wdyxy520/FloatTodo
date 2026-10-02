using FloatTodo.Core.Models;
using FloatTodo.Core.Services;
using Xunit;

namespace FloatTodo.Core.Tests;

public class FeatureGuideTests
{
    [Fact]
    public void FirstRunIntroducesAllThreeFeatures()
    {
        var steps = FeatureGuideService.GetPendingSteps(new(), isFirstRun: true);
        Assert.Equal([FeatureGuideFeature.NewMemo, FeatureGuideFeature.ArchiveTabs, FeatureGuideFeature.DesktopPreview],
            steps.Select(step => step.Feature));
    }

    [Fact]
    public void LegacyUserOnlySeesTheChangedNavigation()
    {
        var steps = FeatureGuideService.GetPendingSteps(new(), isFirstRun: false);
        Assert.Equal(FeatureGuideFeature.ArchiveTabs, Assert.Single(steps).Feature);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CompletingOrSkippingTheTourPreventsRepeatPrompts(bool firstRun)
    {
        var settings = new FeatureGuideSettings { IsIntroductionInProgress = firstRun };
        FeatureGuideService.Complete(settings, FeatureGuideService.GetPendingSteps(settings, firstRun));
        Assert.Empty(FeatureGuideService.GetPendingSteps(settings, isFirstRun: false));
        Assert.False(settings.IsIntroductionInProgress);
    }

    [Fact]
    public void InterruptedIntroductionResumesOnlyUnseenSteps()
    {
        var settings = new FeatureGuideSettings { IsIntroductionInProgress = true };
        FeatureGuideService.MarkSeen(settings, FeatureGuideService.Steps[0]);
        var pending = FeatureGuideService.GetPendingSteps(settings, isFirstRun: false);
        Assert.Equal([FeatureGuideFeature.ArchiveTabs, FeatureGuideFeature.DesktopPreview],
            pending.Select(step => step.Feature));
    }

    [Fact]
    public void SeenStateSurvivesSettingsSaveAndReload()
    {
        var directory = Path.Combine(Path.GetTempPath(), "FloatTodo-guide-" + Guid.NewGuid());
        var path = Path.Combine(directory, "settings.json");
        try
        {
            using var store = new StorageService(path);
            Assert.False(store.HasSettings);
            var settings = store.LoadSettings();
            FeatureGuideService.Complete(settings.FeatureGuide, FeatureGuideService.Steps);
            store.SaveSettingsImmediately(settings);
            Assert.True(store.HasSettings);
            Assert.Empty(FeatureGuideService.GetPendingSteps(store.LoadSettings().FeatureGuide, isFirstRun: false));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
