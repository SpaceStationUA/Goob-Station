// SPDX-License-Identifier: AGPL-3.0-or-later

using System.IO;
using Content.Client.Popups;
using Robust.Client.UserInterface;
using Robust.Shared.Utility;

namespace Content.Client.Construction.UI;

public sealed partial class ConstructionMenu
{
    [Dependency] private readonly IFileDialogManager _dialog = default!;
    [Dependency] private readonly IEntityManager _entities = default!;

    private void InitializePlanFiles()
    {
        LoadPlan.OnPressed += _ => ChoosePlanFile(false);
        SavePlan.OnPressed += _ => ChoosePlanFile(true);
    }

    private async void ChoosePlanFile(bool save)
    {
        if (LoadPlan.Disabled)
            return;

        LoadPlan.Disabled = SavePlan.Disabled = true;
        try
        {
            var filters = new FileDialogFilters(new FileDialogFilters.Group("yml"));
            var system = _entities.System<ConstructionSystem>();
            if (save)
            {
                var plan = system.SavePlan(PlanNote.Text.Trim());
                if (plan == null || await _dialog.SaveFile(filters) is not { } file)
                    return;

                using var writer = new StreamWriter(file.fileStream);
                plan.Write(writer);
                return;
            }

            using var stream = await _dialog.OpenFile(filters, FileAccess.Read);
            if (stream == null || !IsOpen || Disposed || system != _entities.System<ConstructionSystem>())
                return;
            if (stream.Length > ConstructionPlan.MaxBytes)
                throw new InvalidDataException();

            using var reader = new StreamReader(stream, EncodingHelpers.UTF8);
            var loaded = ConstructionPlan.Read(reader);
            PlanNote.Text = loaded.Note;
            if (system.BeginPlan(loaded))
                _entities.System<PopupSystem>().PopupCursor(Loc.GetString("pirate-plan-ready"));
        }
        catch (Exception error)
        {
            Logger.GetSawmill("construction").Warning($"Construction plan file error: {error.Message}");
            if (!Disposed && IsOpen)
                _entities.System<PopupSystem>().PopupCursor(Loc.GetString("pirate-plan-error"));
        }
        finally
        {
            if (!Disposed)
                LoadPlan.Disabled = SavePlan.Disabled = false;
        }
    }
}
