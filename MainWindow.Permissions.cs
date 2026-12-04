using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using Scalpel.Services;

namespace Scalpel
{
    public partial class MainWindow
    {
        // ============================================================
        // Owner permissions (the /P flags of a protected PDF)
        //
        // Scalpel decrypts every protected file into an unprotected working copy at open time, so
        // the file itself no longer enforces anything. The author's restrictions are read from the
        // ORIGINAL file before that happens (OpenFile), kept on the session (DocumentSession
        // .Permissions) and enforced here: every entry point that prints, saves, edits or extracts
        // calls RequirePermission first. The owner password lifts the restrictions for that tab.
        // ============================================================

        /// <summary>True when the active document allows at least one of <paramref name="anyOf"/>.
        /// <see cref="PdfPermissionSet.None"/> means "nothing needed". With no document open the
        /// check passes: the caller's own "open a PDF first" handling applies.</summary>
        private bool HasPermission(PdfPermissionSet anyOf) =>
            anyOf == PdfPermissionSet.None || _doc is null || (_permissions & anyOf) != 0;

        /// <summary>
        /// Gate for a restricted action. True when the active document allows at least one of
        /// <paramref name="anyOf"/>. Otherwise explains that the author does not allow it and asks
        /// for the owner password: the right one lifts every restriction on this document (this
        /// tab only) and returns true; cancelling returns false and the action must not run.
        /// </summary>
        private bool RequirePermission(PdfPermissionSet anyOf)
        {
            if (HasPermission(anyOf)) return true;

            var s = _s;
            Logger.Info("Permissions", "perm.refused", "Action not allowed by the document's owner permissions",
                new { needed = anyOf.ToString(), allowed = s.Permissions.ToString() });

            string message = Loc("Str_Perm_Restricted");
            while (true)
            {
                string? pw = PromptForPassword(s.DisplayName, message, Loc("Str_Perm_Unlock"));
                if (pw is null || !ReferenceEquals(s, _s)) return false;

                if (s.PermissionSource is not null && PdfPermissions.TryUnlock(s.PermissionSource, pw))
                {
                    s.Permissions = PdfPermissionSet.All;
                    Logger.Info("Permissions", "perm.unlocked", "Owner password accepted; restrictions lifted");
                    ApplyPermissionUi(refreshForms: true);
                    SetStatus(Loc("Str_Perm_Unlocked"));
                    return true;
                }

                Logger.Info("Permissions", "perm.unlock.fail", "Owner password rejected");
                message = Loc("Str_Perm_WrongPassword") + "\n\n" + Loc("Str_Perm_Restricted");
            }
        }

        /// <summary>The permission an editing tool needs before it may be armed or used.</summary>
        private static PdfPermissionSet ToolPermission(EditTool tool) => tool switch
        {
            // Marks the user adds on top of the page: annotating is enough, so is full modify.
            EditTool.Text or EditTool.Highlight or EditTool.Draw or EditTool.Line
                or EditTool.Signature or EditTool.Image
                => PdfPermissionSet.Annotate | PdfPermissionSet.Modify,
            EditTool.Crop => PdfPermissionSet.Modify,
            _ => PdfPermissionSet.None,   // Select, Measure: look, do not touch
        };

        /// <summary>
        /// Brings the window in line with the active document's permissions: the status-bar badge,
        /// and no tool the document forbids left armed (a tab switch must not carry the Draw tool
        /// from an editable document into a restricted one). With <paramref name="refreshForms"/>
        /// the form-field overlays are rebuilt, since they are drawn locked while filling is not
        /// allowed.
        /// </summary>
        private void ApplyPermissionUi(bool refreshForms = false)
        {
            bool restricted = _doc is not null && _permissions != PdfPermissionSet.All;
            PermissionBadge.Visibility = restricted ? Visibility.Visible : Visibility.Collapsed;

            if (!HasPermission(ToolPermission(_currentTool)))
                SetTool(EditTool.Select);

            if (refreshForms && _doc is not null && _docHasFormFields)
            {
                var pages = new HashSet<int>(_continuousCanvases.Keys);
                if (PageList.SelectedIndex >= 0) pages.Add(PageList.SelectedIndex);
                foreach (int p in pages)
                {
                    if (!_renderDims.ContainsKey(p)) continue;
                    try { RenderAllAnnotations(p); } catch { }
                }
            }
        }

        /// <summary>Status-bar "restricted" notice: clicking it offers the owner password.</summary>
        private void PermissionBadge_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (_doc is null || _permissions == PdfPermissionSet.All) return;
            RequirePermission(PdfPermissionSet.All & ~_permissions);
        }
    }
}
