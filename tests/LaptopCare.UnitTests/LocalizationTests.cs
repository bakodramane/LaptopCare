using System.Globalization;
using System.Reflection;
using System.Resources;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Browsers;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Localization;
using LaptopCare.Core.Software;
using LaptopCare.Core.Storage;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class LocalizationTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr");

    private static readonly string[] KeyPrefixes =
    [
        "App.", "Nav.", "Common.", "Home.", "Error.", "Action.", "Storage.", "Folder.",
        "AppsMemory.", "Software.", "Browsers.", "Activity.", "Shortcuts.", "Outcome.",
    ];

    [Fact]
    public void EnglishAndFrenchResources_HaveIdenticalKeySets()
    {
        var manager = new ResourceManager("LaptopCare.Core.Resources.Strings", typeof(Strings).Assembly);
        var englishSet = manager.GetResourceSet(English, createIfNotExists: true, tryParents: false);
        var frenchSet = manager.GetResourceSet(French, createIfNotExists: true, tryParents: false);

        Assert.NotNull(englishSet);
        Assert.NotNull(frenchSet);

        var englishKeys = englishSet!.Cast<System.Collections.DictionaryEntry>().Select(entry => (string)entry.Key).ToHashSet(StringComparer.Ordinal);
        var frenchKeys = frenchSet!.Cast<System.Collections.DictionaryEntry>().Select(entry => (string)entry.Key).ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(englishKeys);
        Assert.Empty(englishKeys.Except(frenchKeys).OrderBy(key => key, StringComparer.Ordinal));
        Assert.Empty(frenchKeys.Except(englishKeys).OrderBy(key => key, StringComparer.Ordinal));
    }

    [Fact]
    public void EveryResourceValueIsNonEmptyInBothLanguages()
    {
        var manager = new ResourceManager("LaptopCare.Core.Resources.Strings", typeof(Strings).Assembly);
        foreach (var culture in new[] { English, French })
        {
            var set = manager.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!;
            foreach (System.Collections.DictionaryEntry entry in set)
            {
                var value = entry.Value as string;
                Assert.False(string.IsNullOrWhiteSpace(value), $"Resource '{entry.Key}' is empty for {culture.Name}.");
            }
        }
    }

    [Fact]
    public void CatalogProperties_AreLocalizedInBothLanguagesAndNeverReturnRawKeys()
    {
        var properties = typeof(StringsCatalog)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.PropertyType == typeof(string))
            .ToArray();

        Assert.True(properties.Length > 50);

        var english = new StringsCatalog(English);
        var french = new StringsCatalog(French);
        var different = 0;

        foreach (var property in properties)
        {
            var en = (string)property.GetValue(english)!;
            var fr = (string)property.GetValue(french)!;

            Assert.False(string.IsNullOrWhiteSpace(en), $"{property.Name} is empty in English.");
            Assert.False(string.IsNullOrWhiteSpace(fr), $"{property.Name} is empty in French.");
            Assert.False(IsRawKey(en), $"{property.Name} returned raw key '{en}'.");
            Assert.False(IsRawKey(fr), $"{property.Name} returned raw key '{fr}'.");
            if (!string.Equals(en, fr, StringComparison.Ordinal))
            {
                different++;
            }
        }

        Assert.True(different > 50, "Most visible strings must be translated into French.");
    }

    [Fact]
    public void AllActionsAndOutcomesAndErrors_AreLocalizedInBothLanguages()
    {
        foreach (var catalog in new[] { new StringsCatalog(English), new StringsCatalog(French) })
        {
            foreach (var action in Enum.GetValues<MaintenanceActionId>())
            {
                AssertLocalized(catalog.ActionTitle(action), action);
                AssertLocalized(catalog.ActionDescription(action), action);
                AssertLocalized(catalog.ActionSteps(action), action);
                AssertLocalized(catalog.ActionButton(action), action);
            }

            foreach (var outcome in Enum.GetValues<ActivityOutcome>())
            {
                AssertLocalized(catalog.OutcomeText(outcome), outcome);
            }

            foreach (var category in Enum.GetValues<ErrorCategory>())
            {
                AssertLocalized(catalog.ErrorText(category), category);
            }
        }
    }

    [Fact]
    public void FolderScanEnums_AreLocalizedInBothLanguages()
    {
        foreach (var catalog in new[] { new StringsCatalog(English), new StringsCatalog(French) })
        {
            foreach (var reason in Enum.GetValues<FolderScopeRejectionReason>())
            {
                AssertLocalized(catalog.FolderScopeRejectionText(reason), reason);
            }

            foreach (var reason in Enum.GetValues<StorageSkipReason>())
            {
                AssertLocalized(catalog.FolderSkipReasonText(reason), reason);
            }

            foreach (var outcome in Enum.GetValues<StorageScanOutcome>())
            {
                AssertLocalized(catalog.FolderOutcomeText(outcome), outcome);
            }

            foreach (var outcome in Enum.GetValues<DuplicateDiscoveryOutcome>())
            {
                AssertLocalized(catalog.FolderDuplicateOutcomeText(outcome), outcome);
            }

            foreach (var status in Enum.GetValues<DuplicateComparisonStatus>())
            {
                AssertLocalized(catalog.FolderDuplicateComparisonText(status), status);
            }
        }
    }

    [Fact]
    public void InstalledSoftwareEnums_AreLocalizedInBothLanguages()
    {
        foreach (var catalog in new[] { new StringsCatalog(English), new StringsCatalog(French) })
        {
            foreach (var scope in Enum.GetValues<InstalledSoftwareScope>())
            {
                AssertLocalized(catalog.InstalledSoftwareScopeText(scope), scope);
            }

            foreach (var view in Enum.GetValues<InstalledSoftwareRegistryView>())
            {
                AssertLocalized(catalog.InstalledSoftwareViewText(view), view);
            }

            foreach (var outcome in Enum.GetValues<InstalledSoftwareOutcome>())
            {
                AssertLocalized(catalog.InstalledSoftwareOutcomeText(outcome), outcome);
            }

            foreach (var reason in Enum.GetValues<InstalledSoftwareSkipReason>())
            {
                AssertLocalized(catalog.InstalledSoftwareSkipReasonText(reason), reason);
            }
        }
    }

    [Fact]
    public void InstalledAppsHandoffGuidance_ExplainsOwnershipLimitsAndOfflineStepsInBothLanguages()
    {
        var english = new StringsCatalog(English);
        var french = new StringsCatalog(French);

        var englishGuidance = string.Join(
            " ",
            english.ActionTitle(MaintenanceActionId.OpenInstalledApps),
            english.ActionDescription(MaintenanceActionId.OpenInstalledApps),
            english.ActionSteps(MaintenanceActionId.OpenInstalledApps),
            english.SoftwareUninstallNote);
        var frenchGuidance = string.Join(
            " ",
            french.ActionTitle(MaintenanceActionId.OpenInstalledApps),
            french.ActionDescription(MaintenanceActionId.OpenInstalledApps),
            french.ActionSteps(MaintenanceActionId.OpenInstalledApps),
            french.SoftwareUninstallNote);

        Assert.Contains("Windows", englishGuidance, StringComparison.Ordinal);
        Assert.Contains("Installed apps", englishGuidance, StringComparison.Ordinal);
        Assert.Contains("cannot verify", englishGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("space recovered", englishGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no general undo", englishGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Settings", english.ActionSteps(MaintenanceActionId.OpenInstalledApps), StringComparison.Ordinal);
        Assert.Contains("does not record file paths, application names", english.Get("Activity.HistoryNote"), StringComparison.Ordinal);

        Assert.Contains("Windows", frenchGuidance, StringComparison.Ordinal);
        Assert.Contains("Applications installées", frenchGuidance, StringComparison.Ordinal);
        Assert.Contains("ne peut pas vérifier", frenchGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("espace récupéré", frenchGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("annulation générale", frenchGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Paramètres", french.ActionSteps(MaintenanceActionId.OpenInstalledApps), StringComparison.Ordinal);
        Assert.Contains("les noms d’applications", french.Get("Activity.HistoryNote"), StringComparison.Ordinal);

        foreach (var guidance in new[] { englishGuidance, frenchGuidance })
        {
            Assert.DoesNotContain("UninstallString", guidance, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("QuietUninstallString", guidance, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("msiexec", guidance, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("powershell", guidance, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("cmd.exe", guidance, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void DuplicateRecyclingPlanGuidance_IsLocalizedAndMakesNoRecyclingClaim()
    {
        var english = new StringsCatalog(English);
        var french = new StringsCatalog(French);
        var englishGuidance = string.Join(
            " ",
            english.FolderDuplicatePlanHeading,
            english.FolderDuplicatePlanProposalNotice,
            english.FolderDuplicatePlanExplanation,
            english.FolderDuplicatePlanAvailableNote,
            english.FolderDuplicatePlanNoSelections);
        var frenchGuidance = string.Join(
            " ",
            french.FolderDuplicatePlanHeading,
            french.FolderDuplicatePlanProposalNotice,
            french.FolderDuplicatePlanExplanation,
            french.FolderDuplicatePlanAvailableNote,
            french.FolderDuplicatePlanNoSelections);

        Assert.Contains("proposal", englishGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Nothing has been recycled, deleted or changed", englishGuidance, StringComparison.Ordinal);
        Assert.Contains("Identical content does not prove", englishGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not guaranteed recoverable space", englishGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("at least one unselected copy", englishGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not choose an original", englishGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("logical bytes; not guaranteed recoverable", english.FolderDuplicatePlanSummary(1, 1, 1024), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("partial", english.FolderDuplicatePlanPolicyText(DuplicateDiscoveryOutcome.Partial), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("complete duplicate search", english.FolderDuplicatePlanPolicyText(DuplicateDiscoveryOutcome.Partial), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("cancelled", english.FolderDuplicatePlanPolicyText(DuplicateDiscoveryOutcome.Cancelled), StringComparison.OrdinalIgnoreCase);

        Assert.Contains("proposition", frenchGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Aucun fichier n’a été recyclé, supprimé ou modifié", frenchGuidance, StringComparison.Ordinal);
        Assert.Contains("Un contenu identique ne prouve pas", frenchGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("pas un espace garanti récupérable", frenchGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("au moins une copie non sélectionnée", frenchGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ne désigne pas d’original", frenchGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("octets logiques ; pas un espace garanti récupérable", french.FolderDuplicatePlanSummary(1, 1, 1024), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("partielle", french.FolderDuplicatePlanPolicyText(DuplicateDiscoveryOutcome.Partial), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("recherche complète", french.FolderDuplicatePlanPolicyText(DuplicateDiscoveryOutcome.Partial), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("annulée", french.FolderDuplicatePlanPolicyText(DuplicateDiscoveryOutcome.Cancelled), StringComparison.OrdinalIgnoreCase);

        foreach (var guidance in new[] { englishGuidance, frenchGuidance })
        {
            Assert.DoesNotContain("recycled successfully", guidance, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("space freed", guidance, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("powershell", guidance, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("cmd.exe", guidance, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void DuplicateExplorerHandoffGuidance_IsLocalizedAndMakesNoCleanupOrObservationClaim()
    {
        var english = new StringsCatalog(English);
        var french = new StringsCatalog(French);
        var englishFailureGuidance = string.Join(
            " ",
            Enum.GetValues<ErrorCategory>().Select(english.FolderExplorerFailureGuidance));
        var frenchFailureGuidance = string.Join(
            " ",
            Enum.GetValues<ErrorCategory>().Select(french.FolderExplorerFailureGuidance));
        var englishText = string.Join(
            " ",
            english.FolderDuplicateExplorerGuidance,
            english.FolderDuplicateExplorerButtonName,
            english.FolderDuplicateExplorerTarget("C:\\Scope\\copy.bin", true),
            english.FolderDuplicateExplorerTarget("C:\\Scope\\copy.bin", false),
            english.FolderDuplicateExplorerSuccess("C:\\Scope\\copy.bin"),
            englishFailureGuidance);
        var frenchText = string.Join(
            " ",
            french.FolderDuplicateExplorerGuidance,
            french.FolderDuplicateExplorerButtonName,
            french.FolderDuplicateExplorerTarget("C:\\Scope\\copy.bin", true),
            french.FolderDuplicateExplorerTarget("C:\\Scope\\copy.bin", false),
            french.FolderDuplicateExplorerSuccess("C:\\Scope\\copy.bin"),
            frenchFailureGuidance);

        Assert.Contains("currently selected row", english.FolderDuplicateExplorerGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("separate from the proposed recycling candidates", english.FolderDuplicateExplorerGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("never marks, unmarks or clears", english.FolderDuplicateExplorerGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("passed checks perform no cleanup", english.FolderDuplicateExplorerGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("controlled by you and Windows", english.FolderDuplicateExplorerGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not observe, verify or undo", english.FolderDuplicateExplorerGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("marked as a proposed recycling candidate", english.FolderDuplicateExplorerTarget("C:\\Scope\\copy.bin", true), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not marked as a proposed recycling candidate", english.FolderDuplicateExplorerTarget("C:\\Scope\\copy.bin", false), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("submitted copy", english.FolderDuplicateExplorerSuccess("C:\\Scope\\copy.bin"), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("currently selected", english.FolderDuplicateExplorerSuccess("C:\\Scope\\copy.bin"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Proposal selections were not changed", english.FolderDuplicateExplorerSuccess("C:\\Scope\\copy.bin"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Show the selected duplicate row in Explorer", english.FolderDuplicateExplorerButtonName, StringComparison.OrdinalIgnoreCase);

        Assert.Contains("ligne actuellement sélectionnée", french.FolderDuplicateExplorerGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("distincte des candidats proposés au recyclage", french.FolderDuplicateExplorerGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ne coche, ne décoche et n’efface aucun candidat", french.FolderDuplicateExplorerGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("vérifications réussies n’effectuent aucun nettoyage", french.FolderDuplicateExplorerGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("contrôlée par vous et Windows", french.FolderDuplicateExplorerGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ne peut pas annuler", french.FolderDuplicateExplorerGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("candidate proposée au recyclage", french.FolderDuplicateExplorerTarget("C:\\Scope\\copy.bin", true), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("non marquée comme candidate proposée au recyclage", french.FolderDuplicateExplorerTarget("C:\\Scope\\copy.bin", false), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("copie soumise", french.FolderDuplicateExplorerSuccess("C:\\Scope\\copy.bin"), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("actuellement sélectionnée", french.FolderDuplicateExplorerSuccess("C:\\Scope\\copy.bin"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sélections de candidats n’ont pas été modifiées", french.FolderDuplicateExplorerSuccess("C:\\Scope\\copy.bin"), StringComparison.OrdinalIgnoreCase);

        foreach (var category in Enum.GetValues<ErrorCategory>())
        {
            AssertLocalized(english.FolderExplorerFailureGuidance(category), category);
            AssertLocalized(french.FolderExplorerFailureGuidance(category), category);
        }

        Assert.Contains("File Explorer yourself", englishFailureGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Explorateur de fichiers", frenchFailureGuidance, StringComparison.OrdinalIgnoreCase);

        foreach (var text in new[] { englishText, frenchText })
        {
            Assert.DoesNotContain("recycled successfully", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("space freed", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("powershell", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("cmd.exe", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("explorer.exe /select", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Start-Process", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void DuplicateRevalidationGuidance_IsLocalizedAndClaimsOnlyAPointInTimeCheck()
    {
        var english = new StringsCatalog(English);
        var french = new StringsCatalog(French);
        var englishText = string.Join(
            " ",
            english.FolderDuplicateRevalidationHeading,
            english.FolderDuplicateRevalidationGuidance,
            english.FolderDuplicateRevalidationCheckButton,
            english.FolderDuplicateRevalidationOutcomeText(DuplicateRevalidationOutcome.Passed),
            english.FolderDuplicateRevalidationOutcomeText(DuplicateRevalidationOutcome.Failed),
            english.FolderDuplicateRevalidationOutcomeText(DuplicateRevalidationOutcome.Cancelled),
            english.FolderDuplicateRevalidationResultText(SampleResult(DuplicateRevalidationOutcome.Passed)),
            english.FolderDuplicateRevalidationResultText(SampleResult(DuplicateRevalidationOutcome.Failed)),
            english.FolderDuplicateRevalidationResultText(SampleResult(DuplicateRevalidationOutcome.Cancelled)),
            english.FolderDuplicateRevalidationGroupText(new DuplicateRevalidationGroupResult(
                1, DuplicateRevalidationGroupOutcome.Passed, 1)),
            english.FolderDuplicateRevalidationGroupText(new DuplicateRevalidationGroupResult(
                2, DuplicateRevalidationGroupOutcome.Failed, 1,
                DuplicateRevalidationFailureReason.ChangedOrReplaced,
                DuplicateRevalidationRole.UnselectedComparisonCopy,
                "C:\\Scope\\copy.bin")),
            english.FolderDuplicateRevalidationGroupText(new DuplicateRevalidationGroupResult(
                3, DuplicateRevalidationGroupOutcome.Failed, 1,
                DuplicateRevalidationFailureReason.ContentMismatch)),
            english.FolderDuplicateRevalidationGroupText(new DuplicateRevalidationGroupResult(
                4, DuplicateRevalidationGroupOutcome.Cancelled, 1)),
            english.FolderDuplicateRevalidationGroupText(new DuplicateRevalidationGroupResult(
                5, DuplicateRevalidationGroupOutcome.Skipped, 1)));
        var frenchText = string.Join(
            " ",
            french.FolderDuplicateRevalidationHeading,
            french.FolderDuplicateRevalidationGuidance,
            french.FolderDuplicateRevalidationCheckButton,
            french.FolderDuplicateRevalidationOutcomeText(DuplicateRevalidationOutcome.Passed),
            french.FolderDuplicateRevalidationOutcomeText(DuplicateRevalidationOutcome.Failed),
            french.FolderDuplicateRevalidationOutcomeText(DuplicateRevalidationOutcome.Cancelled),
            french.FolderDuplicateRevalidationResultText(SampleResult(DuplicateRevalidationOutcome.Passed)),
            french.FolderDuplicateRevalidationResultText(SampleResult(DuplicateRevalidationOutcome.Failed)),
            french.FolderDuplicateRevalidationResultText(SampleResult(DuplicateRevalidationOutcome.Cancelled)),
            french.FolderDuplicateRevalidationGroupText(new DuplicateRevalidationGroupResult(
                1, DuplicateRevalidationGroupOutcome.Passed, 1)),
            french.FolderDuplicateRevalidationGroupText(new DuplicateRevalidationGroupResult(
                2, DuplicateRevalidationGroupOutcome.Failed, 1,
                DuplicateRevalidationFailureReason.ChangedOrReplaced,
                DuplicateRevalidationRole.UnselectedComparisonCopy,
                "C:\\Scope\\copy.bin")),
            french.FolderDuplicateRevalidationGroupText(new DuplicateRevalidationGroupResult(
                3, DuplicateRevalidationGroupOutcome.Failed, 1,
                DuplicateRevalidationFailureReason.ContentMismatch)),
            french.FolderDuplicateRevalidationGroupText(new DuplicateRevalidationGroupResult(
                4, DuplicateRevalidationGroupOutcome.Cancelled, 1)),
            french.FolderDuplicateRevalidationGroupText(new DuplicateRevalidationGroupResult(
                5, DuplicateRevalidationGroupOutcome.Skipped, 1)));

        Assert.Contains("point-in-time", english.FolderDuplicateRevalidationGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not permit recycling", english.FolderDuplicateRevalidationGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("fresh content byte for byte", english.FolderDuplicateRevalidationGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not reuse discovery hashes", english.FolderDuplicateRevalidationGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not guarantee", english.FolderDuplicateRevalidationGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Passed", englishText, StringComparison.Ordinal);
        Assert.Contains("Failed", englishText, StringComparison.Ordinal);
        Assert.Contains("Cancelled", englishText, StringComparison.Ordinal);
        Assert.Contains("skipped", englishText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unselected comparison copy", englishText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("changed since discovery", englishText, StringComparison.OrdinalIgnoreCase);

        Assert.Contains("à un instant donné", french.FolderDuplicateRevalidationGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("n’autorise pas le recyclage", french.FolderDuplicateRevalidationGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("octet par octet", french.FolderDuplicateRevalidationGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("empreintes", french.FolderDuplicateRevalidationGuidance, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Réussie", frenchText, StringComparison.Ordinal);
        Assert.Contains("Échouée", frenchText, StringComparison.Ordinal);
        Assert.Contains("Annulée", frenchText, StringComparison.Ordinal);
        Assert.Contains("ignoré", frenchText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("copie de comparaison non sélectionnée", frenchText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("depuis la recherche", frenchText, StringComparison.OrdinalIgnoreCase);

        foreach (var text in new[] { englishText, frenchText })
        {
            Assert.DoesNotContain("recycled successfully", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("space freed", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("powershell", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("cmd.exe", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static DuplicateRevalidationResult SampleResult(DuplicateRevalidationOutcome outcome)
    {
        var result = new DuplicateDiscoveryResult(
            "C:\\Scope",
            DuplicateDiscoveryOutcome.Complete,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch,
            new StorageScanResult(
                "C:\\Scope",
                StorageScanOutcome.Complete,
                DateTimeOffset.UnixEpoch,
                DateTimeOffset.UnixEpoch,
                [],
                new FolderTotals(0, 0, 0, 0, 0, 0, 0),
                [],
                new Dictionary<StorageSkipReason, int>(),
                0,
                false,
                FolderScopeRejectionReason.None),
            0,
            0,
            0,
            0,
            [],
            [],
            new Dictionary<StorageSkipReason, int>(),
            0,
            false,
            FolderScopeRejectionReason.None);
        var session = new DuplicateRecyclingPlanSession();
        session.SetResult(result);
        var plan = session.Current!;
        var groups = new[]
        {
            new DuplicateRevalidationGroupResult(1, DuplicateRevalidationGroupOutcome.Passed, 1),
            new DuplicateRevalidationGroupResult(2, DuplicateRevalidationGroupOutcome.Failed, 1,
                DuplicateRevalidationFailureReason.ContentMismatch),
            new DuplicateRevalidationGroupResult(3, DuplicateRevalidationGroupOutcome.Cancelled, 1),
            new DuplicateRevalidationGroupResult(4, DuplicateRevalidationGroupOutcome.Skipped, 1),
        };
        return new DuplicateRevalidationResult(
            plan,
            result,
            plan.SelectionVersion,
            outcome,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch,
            groups);
    }

    [Fact]
    public void UnknownKeyReturnsKeyAndUnknownCultureFallsBackToEnglish()
    {
        Assert.Equal("missing.key", Strings.Get("missing.key", English));
        Assert.Equal(Strings.Get("Home.Title", English), Strings.Get("Home.Title", CultureInfo.GetCultureInfo("de-DE")));
        Assert.Equal(Strings.Get("Home.Title", French), Strings.Get("Home.Title", French));
        Assert.NotEqual(Strings.Get("Home.Title", English), Strings.Get("Home.Title", French));
    }

    [Theory]
    [InlineData("auto", "fr-FR", "fr")]
    [InlineData("auto", "fr", "fr")]
    [InlineData("auto", "en-US", "en-GB")]
    [InlineData("auto", "de-DE", "en-GB")]
    [InlineData("auto", "ja-JP", "en-GB")]
    [InlineData("fr", "en-US", "fr")]
    [InlineData("en-GB", "fr-FR", "en-GB")]
    [InlineData("unknown", "fr-FR", "fr")]
    [InlineData(null, "en-US", "en-GB")]
    public void LanguageResolver_HandlesPreferenceAndSystemLanguage(string? preference, string uiCulture, string expected)
    {
        Assert.Equal(expected, SupportedLanguage.Resolve(preference, CultureInfo.GetCultureInfo(uiCulture)));
    }

    [Fact]
    public void NormalizePreference_OnlyAcceptsSupportedValues()
    {
        Assert.Equal("auto", SupportedLanguage.NormalizePreference("bogus"));
        Assert.Equal("auto", SupportedLanguage.NormalizePreference(null));
        Assert.Equal("fr", SupportedLanguage.NormalizePreference("fr"));
        Assert.Equal("en-GB", SupportedLanguage.NormalizePreference("en-GB"));
    }

    [Fact]
    public void BrowserGuides_UseFixedInternalAddressesAndHaveLocalizedText()
    {
        Assert.Equal(3, BrowserGuides.All.Count);
        Assert.Equal(
            new[] { "edge", "chrome", "firefox" },
            BrowserGuides.All.Select(guide => guide.Id).ToArray());
        Assert.Equal(
            new[] { "edge://extensions", "chrome://extensions", "about:addons" },
            BrowserGuides.All.Select(guide => guide.InternalAddress).ToArray());
        Assert.Equal(
            new[] { "edge://settings/clearBrowserData", "chrome://settings/clearBrowserData", "about:preferences#privacy" },
            BrowserGuides.All.Select(guide => guide.CacheInternalAddress).ToArray());

        foreach (var guide in BrowserGuides.All)
        {
            foreach (var address in new[] { guide.InternalAddress, guide.CacheInternalAddress })
            {
                Assert.False(string.IsNullOrWhiteSpace(address));
                Assert.DoesNotContain(" ", address, StringComparison.Ordinal);
                Assert.DoesNotContain("http://", address, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("https://", address, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("ms-settings:", address, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("\\", address, StringComparison.Ordinal);
                Assert.True(
                    address.StartsWith("edge://", StringComparison.Ordinal) ||
                    address.StartsWith("chrome://", StringComparison.Ordinal) ||
                    address.StartsWith("about:", StringComparison.Ordinal),
                    $"Unexpected browser address '{address}'.");
            }
        }

        foreach (var catalog in new[] { new StringsCatalog(English), new StringsCatalog(French) })
        {
            foreach (var guide in BrowserGuides.All)
            {
                AssertLocalized(catalog.GetBrowserTitle(guide), guide.Id);
                AssertLocalized(catalog.GetBrowserMenu(guide), guide.Id);
                AssertLocalized(catalog.GetBrowserCacheMenu(guide), guide.Id);
            }
        }

        Assert.False(BrowserGuides.TryGet("not-a-browser", out _));
        Assert.True(BrowserGuides.TryGet("firefox", out var firefox));
        Assert.Equal("about:addons", firefox.InternalAddress);
        Assert.Equal("about:preferences#privacy", firefox.CacheInternalAddress);
    }

    [Fact]
    public void BrowserCacheGuidance_IsLocalizedAndPreservesSafetyAndDataDistinctions()
    {
        var english = new StringsCatalog(English);
        var french = new StringsCatalog(French);
        var englishText = string.Join(
            " ",
            english.BrowsersIntro,
            english.BrowsersCacheHeading,
            english.BrowsersStep1,
            english.BrowsersStep2,
            english.BrowsersStep3,
            english.BrowsersStep4,
            english.BrowsersDataHeading,
            english.BrowsersDataDistinction,
            english.BrowsersCacheEffects,
            english.BrowsersControlsHeading,
            english.BrowsersControlsNote,
            english.BrowsersExtensionsLabel,
            english.BrowsersCacheControlsLabel,
            english.BrowsersAddressLabel,
            english.BrowsersCacheAddressLabel,
            string.Join(" ", BrowserGuides.All.Select(guide =>
                $"{english.GetBrowserTitle(guide)} {english.GetBrowserMenu(guide)} {english.GetBrowserCacheMenu(guide)}")));
        var frenchText = string.Join(
            " ",
            french.BrowsersIntro,
            french.BrowsersCacheHeading,
            french.BrowsersStep1,
            french.BrowsersStep2,
            french.BrowsersStep3,
            french.BrowsersStep4,
            french.BrowsersDataHeading,
            french.BrowsersDataDistinction,
            french.BrowsersCacheEffects,
            french.BrowsersControlsHeading,
            french.BrowsersControlsNote,
            french.BrowsersExtensionsLabel,
            french.BrowsersCacheControlsLabel,
            french.BrowsersAddressLabel,
            french.BrowsersCacheAddressLabel,
            string.Join(" ", BrowserGuides.All.Select(guide =>
                $"{french.GetBrowserTitle(guide)} {french.GetBrowserMenu(guide)} {french.GetBrowserCacheMenu(guide)}")));

        Assert.Contains("Cached images and files", english.BrowsersStep3, StringComparison.Ordinal);
        Assert.Contains("Temporary cached files and pages", english.BrowsersStep3, StringComparison.Ordinal);
        Assert.Contains("Cookies and site data", english.BrowsersDataDistinction, StringComparison.Ordinal);
        Assert.Contains("Browsing history", english.BrowsersDataDistinction, StringComparison.Ordinal);
        Assert.Contains("download history and downloaded files", english.BrowsersDataDistinction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("saved passwords", english.BrowsersDataDistinction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("autofill and form data", english.BrowsersDataDistinction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("do not select these unrelated categories", english.BrowsersDataDistinction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("temporarily slow page loads", english.BrowsersCacheEffects, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not guarantee a particular amount of recovered space", english.BrowsersCacheEffects, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not estimate cache size", english.BrowsersCacheEffects, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not perform, observe or verify cleanup", english.BrowsersStep4, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("never reads profiles, detects browsing activity", english.BrowsersIntro, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not read profiles or detect browsing activity", english.BrowsersStep1, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("never opens a browser", english.BrowsersControlsNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Edge and Chrome", english.BrowsersStep3, StringComparison.Ordinal);
        Assert.Contains("Firefox", english.BrowsersStep3, StringComparison.Ordinal);
        Assert.Contains("Privacy, search, and services", english.GetBrowserCacheMenu(BrowserGuides.All[0]), StringComparison.Ordinal);
        Assert.Contains("Delete browsing data", english.GetBrowserCacheMenu(BrowserGuides.All[1]), StringComparison.Ordinal);
        Assert.Contains("Clear Recent History", english.GetBrowserCacheMenu(BrowserGuides.All[2]), StringComparison.Ordinal);
        Assert.Contains("Privacy & Security", english.GetBrowserCacheMenu(BrowserGuides.All[2]), StringComparison.Ordinal);

        Assert.Contains("Images et fichiers en cache", french.BrowsersStep3, StringComparison.Ordinal);
        Assert.Contains("Fichiers et pages en cache temporaire", french.BrowsersStep3, StringComparison.Ordinal);
        Assert.Contains("cookies et données de site", french.BrowsersDataDistinction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("historique de navigation", french.BrowsersDataDistinction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("fichiers téléchargés", french.BrowsersDataDistinction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("mots de passe enregistrés", french.BrowsersDataDistinction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("saisie automatique et de formulaire", french.BrowsersDataDistinction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ne sélectionnez pas ces catégories sans rapport", french.BrowsersDataDistinction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ralentir temporairement le chargement", french.BrowsersCacheEffects, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ne garantit aucune quantité précise d’espace récupéré", french.BrowsersCacheEffects, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("n’estime pas la taille du cache", french.BrowsersCacheEffects, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("n’effectue, n’observe et ne vérifie aucun nettoyage", french.BrowsersStep4, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ne lit jamais les profils, ne détecte aucune activité de navigation", french.BrowsersIntro, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ne lit pas les profils", french.BrowsersStep1, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ne détecte pas l’activité de navigation", french.BrowsersStep1, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("n’ouvre jamais de navigateur", french.BrowsersControlsNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Confidentialité, recherche et services", french.GetBrowserCacheMenu(BrowserGuides.All[0]), StringComparison.Ordinal);
        Assert.Contains("Supprimer les données de navigation", french.GetBrowserCacheMenu(BrowserGuides.All[1]), StringComparison.Ordinal);
        Assert.Contains("Effacer l’historique récent", french.GetBrowserCacheMenu(BrowserGuides.All[2]), StringComparison.Ordinal);
        Assert.Contains("Vie privée et sécurité", french.GetBrowserCacheMenu(BrowserGuides.All[2]), StringComparison.Ordinal);

        foreach (var text in new[] { englishText, frenchText })
        {
            Assert.DoesNotContain("http://", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("https://", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("powershell", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("cmd.exe", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("recycled successfully", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("verified cleanup", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("guaranteed space", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void FolderUsageSummaryText_IsLocalizedAndDefinesLogicalSizeAndDenominatorWithoutCleanupClaims()
    {
        var english = new StringsCatalog(English);
        var french = new StringsCatalog(French);
        var sampleSummary = new FolderUsageSummary(
            1024,
            1,
            0,
            0,
            [new FolderUsageGroup("Docs", 1024, 1)],
            0,
            0,
            0,
            1,
            FolderUsageSummary.DefaultMaximumFolderGroups);
        var englishText = string.Join(
            " ",
            english.FolderUsageHeading,
            english.FolderUsageIntro,
            english.FolderUsageGroupingRule(8),
            english.FolderUsageDenominatorNote,
            english.FolderUsageCountingNote,
            english.FolderUsageSkippedNote(2),
            english.FolderUsagePartialNote,
            english.FolderUsageCancelledNote,
            english.FolderUsageEmptyNote,
            english.FolderUsageZeroBytesNote,
            english.FolderUsageInaccessibleNote,
            english.FolderUsageTotal(sampleSummary),
            english.FolderUsageOtherFoldersLabel(3),
            english.FolderUsageRootFilesLabel,
            english.FolderUsagePercent(12.5),
            english.FolderUsageValue("1 KiB", "12.5%"),
            english.FolderUsageRowAccessible("Docs", "1 KiB", "12.5%"));
        var frenchText = string.Join(
            " ",
            french.FolderUsageHeading,
            french.FolderUsageIntro,
            french.FolderUsageGroupingRule(8),
            french.FolderUsageDenominatorNote,
            french.FolderUsageCountingNote,
            french.FolderUsageSkippedNote(2),
            french.FolderUsagePartialNote,
            french.FolderUsageCancelledNote,
            french.FolderUsageEmptyNote,
            french.FolderUsageZeroBytesNote,
            french.FolderUsageInaccessibleNote,
            french.FolderUsageTotal(sampleSummary),
            french.FolderUsageOtherFoldersLabel(3),
            french.FolderUsageRootFilesLabel,
            french.FolderUsagePercent(12.5),
            french.FolderUsageValue("1 KiB", "12,5 %"),
            french.FolderUsageRowAccessible("Docs", "1 KiB", "12,5 %"));

        Assert.Contains("Observed logical size", english.FolderUsageIntro, StringComparison.Ordinal);
        Assert.Contains("not allocated disk space, reclaimable space or duplicate savings", english.FolderUsageIntro, StringComparison.Ordinal);
        Assert.Contains("8 immediate child folders", english.FolderUsageGroupingRule(8), StringComparison.Ordinal);
        Assert.Contains("Other folders", english.FolderUsageGroupingRule(8), StringComparison.Ordinal);
        Assert.Contains("Files directly in the selected folder", english.FolderUsageGroupingRule(8), StringComparison.Ordinal);
        Assert.Contains("logical bytes of all files included in the current scan result", english.FolderUsageDenominatorNote, StringComparison.Ordinal);
        Assert.Contains("not a share of the drive capacity", english.FolderUsageDenominatorNote, StringComparison.Ordinal);
        Assert.Contains("duplicate identities", english.FolderUsageCountingNote, StringComparison.Ordinal);
        Assert.Contains("not estimated", english.FolderUsageSkippedNote(2), StringComparison.Ordinal);
        Assert.Contains("partial", english.FolderUsagePartialNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("cancelled", english.FolderUsageCancelledNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("No files were included", english.FolderUsageEmptyNote, StringComparison.Ordinal);
        Assert.Contains("zero logical bytes", english.FolderUsageZeroBytesNote, StringComparison.Ordinal);
        Assert.Contains("could not be scanned", english.FolderUsageInaccessibleNote, StringComparison.Ordinal);
        Assert.Contains("Other folders (3 folders)", english.FolderUsageOtherFoldersLabel(3), StringComparison.Ordinal);
        Assert.Contains("Files directly in this folder", english.FolderUsageRootFilesLabel, StringComparison.Ordinal);
        Assert.Contains("12.5%", english.FolderUsagePercent(12.5), StringComparison.Ordinal);
        Assert.Contains("current scan result", english.FolderUsageRowAccessible("Docs", "1 KiB", "12.5%"), StringComparison.OrdinalIgnoreCase);

        Assert.Contains("Taille logique observée", french.FolderUsageIntro, StringComparison.Ordinal);
        Assert.Contains("et non l’espace alloué sur disque, l’espace récupérable ou les économies liées aux doublons", french.FolderUsageIntro, StringComparison.Ordinal);
        Assert.Contains("8 dossiers enfants directs", french.FolderUsageGroupingRule(8), StringComparison.Ordinal);
        Assert.Contains("Autres dossiers", french.FolderUsageGroupingRule(8), StringComparison.Ordinal);
        Assert.Contains("dénominateur", french.FolderUsageDenominatorNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("capacité du disque", french.FolderUsageDenominatorNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("identités en double", french.FolderUsageCountingNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("pas estimée", french.FolderUsageSkippedNote(2), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("partiel", french.FolderUsagePartialNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("annulée", french.FolderUsageCancelledNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Aucun fichier", french.FolderUsageEmptyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("nulle", french.FolderUsageZeroBytesNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("n’a pas pu être analysé", french.FolderUsageInaccessibleNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Autres dossiers (3 dossiers)", french.FolderUsageOtherFoldersLabel(3), StringComparison.Ordinal);
        Assert.Contains("Fichiers directement dans ce dossier", french.FolderUsageRootFilesLabel, StringComparison.Ordinal);
        Assert.Contains("12,5 %", french.FolderUsagePercent(12.5), StringComparison.Ordinal);
        Assert.Contains("résultat d’analyse actuel", french.FolderUsageRowAccessible("Docs", "1 KiB", "12,5 %"), StringComparison.OrdinalIgnoreCase);

        foreach (var text in new[] { englishText, frenchText })
        {
            Assert.DoesNotContain("space freed", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("recycled successfully", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("verified cleanup", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("guaranteed reclaimable", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("powershell", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void AssertLocalized(string value, object context)
    {
        Assert.False(string.IsNullOrWhiteSpace(value), $"Missing text for {context}.");
        Assert.False(IsRawKey(value), $"Raw resource key '{value}' returned for {context}.");
    }

    private static bool IsRawKey(string value) =>
        KeyPrefixes.Any(prefix => value.StartsWith(prefix, StringComparison.Ordinal) && !value.Contains(' '));
}
