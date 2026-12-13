using System;
using System.Collections.Generic;
using PdfSharpCore.Pdf;

namespace Scalpel
{
    public partial class MainWindow
    {
        // ============================================================
        // Document session: everything that belongs to ONE open document (one tab).
        //
        // The fields below USED to be MainWindow fields. They are now same-named properties that
        // forward to the ACTIVE session `_s`, so existing code (`_doc`, `_annotations`, `_isDirty`,
        // ...) keeps compiling and always talks to the tab being shown. Switching tabs is `_s = next`
        // plus a UI rebind; nothing is copied, so nothing can be forgotten.
        //
        // Async code that must keep writing to the document it started on captures `var s = _s;`
        // and uses `s.X` after an await, never the forwarding property.
        // ============================================================

        private sealed class DocumentSession
        {
            public Guid Id { get; } = Guid.NewGuid();

            // Model
            public PdfDocument? Doc;
            public string? WorkingPath;        // was _currentFile: temp/working copy PDFium renders
            public string? OriginalPath;       // was _originalFile: user's real file path; survives temp swaps from crop/rotate, used by Save

            /// <summary>Set on a tab restored at startup (Task 12: reopen open tabs) whose document
            /// has not been loaded yet - a background tab from the last session, not the one that
            /// was active. <see cref="OriginalPath"/> is set to the same path so the tab shows a
            /// real name and tooltip while empty; MaterializeDeferred (MainWindow.Tabs.cs) loads the
            /// file into this same session and clears this field the first time the tab is
            /// activated. Never set together with <see cref="Doc"/> being non-null.</summary>
            public string? DeferredPath;

            /// <summary>True when the open document needed a password or carried owner restrictions.
            /// Scalpel decrypts to a working copy at open time, so every save writes an unprotected
            /// PDF; this makes that visible instead of silent.</summary>
            public bool OpenedProtected;

            /// <summary>What the author of the open document allows (its owner permissions), read
            /// from the ORIGINAL file before any decrypt/strip (MainWindow.Permissions.cs). Scalpel
            /// works on an unprotected copy, so these are enforced by the UI gates instead of by the
            /// file. All for an unprotected document or once the owner password was entered.</summary>
            public Scalpel.Services.PdfPermissionSet Permissions = Scalpel.Services.PdfPermissionSet.All;

            /// <summary>The file <see cref="Permissions"/> were read from (the user's original, or its
            /// local copy for a network path): the owner password is checked against it.</summary>
            public string? PermissionSource;

            /// <summary>Set by OpenFile for the duration of the open chain only: the permissions
            /// (and their source) that ResetSessionContent installs instead of All, so the very first
            /// render (form fields included) already sees the document's restrictions.</summary>
            public Scalpel.Services.PdfPermissionSet? PendingPermissions;
            public string? PendingPermissionSource;

            /// <summary>True when the open document has fillable form fields. The viewer draws those
            /// as live controls, so the page raster must NOT also bake them in or the two show through
            /// each other as ghost text.</summary>
            public bool HasFormFields;

            /// <summary>Set when a field's appearance stream could not be generated, so the save can
            /// fall back to asking the viewer to build appearances itself.</summary>
            public bool FormAppearanceFailed;

            public bool IsDirty;

            /// <summary>Counts the Save / Save As writes of the user's file that completed (the file is
            /// whole on disk). Callers that start a save compare it before and after to know it really
            /// wrote, rather than guessing from file times (the Fill and sign wizard's Save).</summary>
            public int SavesWritten;

            public readonly Dictionary<int, List<PageAnnotation>> Annotations = [];
            public readonly Dictionary<int, (int w, int h)> RenderDims = [];

            // Stores the PDF /Rotate value for each page.  The temp file used by Docnet has
            // rotation stripped to zero so FPDF_GetPageWidth/Height returns MediaBox dims and
            // the content isn't clipped; RotateBitmap is applied at render time instead.
            public readonly Dictionary<int, int> PageRotations = [];

            // Form filling — text/check keyed by widget object number; radio keyed by field name
            public readonly Dictionary<int, string> FormText = [];
            public readonly Dictionary<int, bool> FormCheck = [];
            public readonly Dictionary<string, string> FormRadio = [];

            /// <summary>The fillable widgets (FormFieldLocator) of <see cref="FormFieldsDoc"/> at
            /// <see cref="FormFieldsPageCount"/> pages, cached so the Fill and sign wizard does not
            /// parse the document on every entry, tab switch and render (LocateFormFields in
            /// MainWindow.Forms.cs). A reopened document is a new object, so a reload, a page
            /// operation or a save that reopens misses the cache by itself; SaveTempAndReload and
            /// ResetSessionContent also clear it.</summary>
            public IReadOnlyList<Scalpel.Services.FormFieldRef>? FormFields;
            public PdfDocument? FormFieldsDoc;
            public int FormFieldsPageCount;

            // Undo stack — each entry is either an annotation removal or a full document snapshot.
            // Redo needs the annotation object itself: an Annotation undo only records "remove the
            // last annotation on page N", which cannot be reversed without the removed instance.
            public readonly Stack<UndoEntry> Undo = new();
            public readonly Stack<UndoEntry> Redo = new();

            // Printed blanks ("Name: ......" on a flattened form) are just text runs of dots or
            // underscores, so they are found once per page and cached; a text click never pays for a
            // PdfPig parse twice.
            public Dictionary<int, List<Scalpel.Services.TextEntryPlaceholder.Candidate>> BlankCache = [];

            // Whole-document search results (PDF-space rects per page), shown by Read's search tool
            // (MainWindow.Search.cs / MainWindow.ReadPanel.cs). SearchQuery (below) is what the user
            // typed; both survive a tab switch. The results are shown only while they are fresh (same
            // document object and query, SearchIsFresh) and are dropped on a reload (ForgetSearchResults).
            public readonly Dictionary<int, List<(double left, double bottom, double right, double top)>> SearchRects = [];
            public readonly List<int> SearchPages = [];
            /// <summary>One entry per match, in document order (the k-th hit of a page is that page's k-th rect).</summary>
            public readonly List<Scalpel.Services.SearchHit> SearchHits = [];
            /// <summary>PdfPig page size (points) of each page with a match, for drawing its highlights.</summary>
            public readonly Dictionary<int, (double w, double h)> SearchPageSizes = [];
            /// <summary>The current match: an index into <see cref="SearchHits"/> (-1: none).</summary>
            public int SearchCursor = -1;
            /// <summary>The document and the query the results were found for (null: no results held).</summary>
            public PdfDocument? SearchDoc;
            public string? SearchRanFor;
            public bool SearchFailed;

            // View (restored when the tab is shown again)
            public double ZoomLevel = 1.0;
            public FitMode FitMode = FitMode.None;
            public ViewMode ViewMode = ViewMode.Continuous;
            public int PageIndex = 0;
            public double ScrollH = 0, ScrollV = 0;
            public string? SearchQuery = null;
            public DateTime LastActivated = DateTime.UtcNow;

            /// <summary>Read's "Rotate view" (0, 90, 180 or 270, clockwise): a display-only turn of the
            /// pages on screen (MainWindow.ViewMode.cs). Never written to the PDF, not persisted, back to
            /// 0 whenever the document's pages are (re)loaded (ResetSessionContent).</summary>
            public int ViewRotation;

            /// <summary>The last finished measurement in this document ("12.3 mm / ..."), shown by Mark up's
            /// Measure tool (MainWindow.Toolbox.cs); null until the first one.</summary>
            public string? LastMeasurement;

            /// <summary>Mark up's Comments panel (MainWindow.Comments.cs): the edits not applied yet, and
            /// which comment cards have their edit boxes open. Kept across re-renders and tool changes in
            /// this tab, rebuilt when the document's comments change, discarded on a tab switch.</summary>
            public Scalpel.Services.CommentEditSet? CommentEdits;
            public readonly HashSet<int> CommentEditorsOpen = [];

            /// <summary>Organize pages (MainWindow.OrganizePanel.cs): the layout this document showed
            /// before Organize switched it to Grid, put back when it leaves Organize unless the user
            /// picked another layout meanwhile (SetViewMode clears it then). Null: nothing to restore.</summary>
            public ViewMode? ViewModeBeforeOrganize;
            /// <summary>The zoom and fit that went with <see cref="ViewModeBeforeOrganize"/>; put back with it.</summary>
            public double ZoomBeforeOrganize = 1.0;
            public FitMode FitModeBeforeOrganize = FitMode.None;
            /// <summary>True from the moment Organize took this document's layout over (switched it to
            /// Grid, or found it on Grid) until it leaves Organize again.</summary>
            public bool InOrganizeLayout;
            /// <summary>True while Organize shows Single page in place of its Grid because the Crop tool
            /// is in hand; putting the tool down goes back to Grid. Not the user's own layout choice.</summary>
            public bool OrganizeCropView;

            /// <summary>The page grid's selection anchor (0-based): where the last plain or Ctrl click
            /// landed, the far end of a Shift+click run (Services/PageSelectionModel). -1: none.</summary>
            public int GridSelectionAnchor = -1;

            /// <summary>Organize pages: the pages (0-based, sorted) its in-panel "Delete pages?" card
            /// asks about while it is open. Dropped when the selection changes and when the tab is left.</summary>
            public int[]? OrganizeDeleteConfirm;

            /// <summary>Organize's Straighten (MainWindow.Straighten.cs): the open corner pick (page,
            /// its rendering, the corners so far), shown over the canvas while the row is on screen.
            /// Null: no pick. Ended by Apply, Cancel, Esc, leaving the row, task or tab, and a reload
            /// of the pages.</summary>
            public StraightenPick? StraightenPick;

            // Task Home (MainWindow.TaskRail.cs): the task shown for this document and each task's
            // half-finished wizard, kept per tab and restored on a tab switch (not persisted).
            public readonly Scalpel.Services.Wizards.WizardSessionState Wizards = new();
            /// <summary>The last task other than Home: what a tab switch, or leaving Home, shows.</summary>
            public Scalpel.Services.Wizards.TaskId LastDocumentTask = Scalpel.Services.Wizards.TaskId.Read;

            // Sidebar thumbnails. Kept per session so returning to a tab shows its own pages at
            // once, and so a reload never seeds the list with another document's images.
            public PageThumbnailVm[]? Thumbs;
            public string? ThumbsForPath;      // the working file Thumbs were rendered from
            public System.Threading.CancellationTokenSource? ThumbCts;

            public string DisplayName =>
                string.IsNullOrEmpty(OriginalPath) ? "Untitled.pdf" : System.IO.Path.GetFileName(OriginalPath);

            /// <summary>A fresh session that inherits the view preferences of <paramref name="template"/>
            /// (its own layout, not the Grid that Organize pages put on it for the time being).</summary>
            public static DocumentSession CreateLike(DocumentSession? template)
            {
                if (template?.ViewModeBeforeOrganize is ViewMode before)
                    return new() { ZoomLevel = template.ZoomBeforeOrganize, FitMode = template.FitModeBeforeOrganize, ViewMode = before };
                return new()
                {
                    ZoomLevel = template?.ZoomLevel ?? 1.0,
                    FitMode = template?.FitMode ?? FitMode.None,
                    ViewMode = template?.ViewMode ?? ViewMode.Continuous,
                };
            }
        }

        /// <summary>The session shown in the window. Never null.</summary>
        private DocumentSession _s = new();

        // ---- forwarding shim (one line per former field) ----
        private PdfDocument? _doc { get => _s.Doc; set => _s.Doc = value; }
        private string? _currentFile { get => _s.WorkingPath; set => _s.WorkingPath = value; }
        private string? _originalFile { get => _s.OriginalPath; set => _s.OriginalPath = value; }
        private bool _openedProtected { get => _s.OpenedProtected; set => _s.OpenedProtected = value; }
        private Scalpel.Services.PdfPermissionSet _permissions { get => _s.Permissions; set => _s.Permissions = value; }
        private bool _docHasFormFields { get => _s.HasFormFields; set => _s.HasFormFields = value; }
        private bool _formAppearanceFailed { get => _s.FormAppearanceFailed; set => _s.FormAppearanceFailed = value; }
        private bool _isDirty { get => _s.IsDirty; set => _s.IsDirty = value; }
        private Dictionary<int, List<PageAnnotation>> _annotations => _s.Annotations;
        private Dictionary<int, (int w, int h)> _renderDims => _s.RenderDims;
        private Dictionary<int, int> _pageRotations => _s.PageRotations;
        private Dictionary<int, string> _formTextValues => _s.FormText;
        private Dictionary<int, bool> _formCheckValues => _s.FormCheck;
        private Dictionary<string, string> _formRadioValues => _s.FormRadio;
        private Stack<UndoEntry> _undoStack => _s.Undo;
        private Stack<UndoEntry> _redoStack => _s.Redo;
        private Dictionary<int, List<Scalpel.Services.TextEntryPlaceholder.Candidate>> _blankCache
        { get => _s.BlankCache; set => _s.BlankCache = value; }
        private Dictionary<int, List<(double left, double bottom, double right, double top)>> _allSearchRects => _s.SearchRects;
        private double _zoomLevel { get => _s.ZoomLevel; set => _s.ZoomLevel = value; }
        private FitMode _fitMode { get => _s.FitMode; set => _s.FitMode = value; }
        private ViewMode _viewMode { get => _s.ViewMode; set => _s.ViewMode = value; }
        private System.Threading.CancellationTokenSource? _thumbCts { get => _s.ThumbCts; set => _s.ThumbCts = value; }
        private string? _lastMeasurement { get => _s.LastMeasurement; set => _s.LastMeasurement = value; }
        private int _viewRotation { get => _s.ViewRotation; set => _s.ViewRotation = value; }
        private ViewMode? _viewModeBeforeOrganize { get => _s.ViewModeBeforeOrganize; set => _s.ViewModeBeforeOrganize = value; }
        private int _gridSelectionAnchor { get => _s.GridSelectionAnchor; set => _s.GridSelectionAnchor = value; }
        private StraightenPick? _straightenPick { get => _s.StraightenPick; set => _s.StraightenPick = value; }
    }
}
