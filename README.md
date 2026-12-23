# D365ERDiffTool

Compares two exported D365 Finance & Operations **Electronic Reporting** configuration XML files —
two versions of the same configuration, or a derived configuration against the base it was built
from.

WPF, .NET 8, MVVM. Two packages:
[D365KnowledgeBase.ERParser](https://www.nuget.org/packages/D365KnowledgeBase.ERParser), which reads the exports,
and [WpfKit](https://www.nuget.org/packages/WpfKit): the dark theme, the settings file and the window placement.

`.\publish.ps1` builds `publish\single\D365ERDiffTool.exe`: one self-contained file (win-x64) that runs without .NET
installed, plus the same as a zipped folder for machines that block programs unpacking to `%TEMP%`. The font scale and
the window's size, position and maximized state are kept in `%APPDATA%\D365ERDiffTool\settings.json`.

## Demo

![alt text](screenshots/demo_1_tree.png)
![alt text](screenshots/demo_2_plain.png)

## What it does

Pick two files on the top bar and press **Compare**. The result is shown two ways, switched with the
**Tree view** checkbox, which is on by default:

**Tree view** — the objects inside the files, merged into one tree with the differences marked.
Format components carry their bindings folded in, so a changed expression appears on the element it
belongs to instead of in a separate list keyed by GUID. Selecting a node shows its properties left
against right, again with the changed words highlighted. **Changes only** hides the branches that
are identical on both sides. **+** and **−** open and close the selected branch and everything below
it in one go, rather than a level at a time — a bound value can sit four levels under the element
that carries it.

Selecting a row never moves the view. Only a row that falls outside the viewport scrolls, and then
by the least it takes to show that one row.

**XML view** — a side-by-side line diff in the style of a merge tool. Deletions wash red on the
left, insertions green on the right, and a line changed on both sides shows the changed *words*
picked out rather than the whole line. Line numbers stay pinned while the code scrolls sideways,
the two panes scroll together, and the strip down the right edge maps every change in the file and
jumps to one when clicked. Click or drag in either pane to place a cursor and select text; Ctrl+C
or the right-click menu copies it. A selection stays within one pane, and the empty half opposite
an insertion contributes nothing to what is copied.

The cursor behaves as a text cursor: it blinks at the rate set in Windows, arrow keys move it,
Shift extends the selection instead of dropping it, Ctrl+Left and Ctrl+Right step by word — over a
whole GUID or dotted path in one press, not stopping at every hyphen — Home and End go to the ends
of the line, Ctrl+Home and Ctrl+End to the ends of the file, Page Up and Page Down by a screen, and
Ctrl+A takes everything on that side. The view scrolls to follow it.

In the tree's details pane the property name and both values are selectable and copyable too.

`Previous` / `Next` (Shift+F8 / F8) step through the changes in whichever view is showing, measured
**from the cursor** — click somewhere in a pane, or select a node in the tree, and the next step
starts from there rather than carrying on from wherever it left off. F5 re-runs the comparison.

**Ignore GUIDs** treats values that differ only in their object ids as unchanged, in both views.
See below for what it is worth in practice.

**Ignore version** treats the revision of a *referenced* object as noise — the `v259` a data source
carries because of the model it reads, not because of anything the configuration does. The
configuration's own version is untouched: comparing two versions of one file is the whole point of
it, so `Version` and `Public version` keep counting.

**Font ×** scales the whole window, 0.5 to 3, and is remembered in
`%APPDATA%\D365ERDiffTool\settings.json`. It starts at 1.2. The layout is scaled rather than the
font alone, because the templates set explicit sizes — the diff panes are Consolas 12 whatever the
window says. The panes keep laying out in unscaled units underneath, so the row and column
arithmetic their cursor depends on is unaffected.

## When the two files do not match

Comparing a format against a model mapping is refused rather than attempted: the two share nothing
to align — not a component, not a binding, not a data source — so the result would be a wall of
differences that says only that they are different documents. The tool says which type each file is
and stops. The same happens when a file is not a recognisable ER export at all.

Passing two file paths on the command line opens the tool already compared:

```bash
D365ERDiffTool.exe "old.xml" "new.xml"
```

## Why the tree view is not just a second text diff

Identity, not position, is what matches two nodes:

| Node | Key |
|---|---|
| Format component | `ID.` GUID |
| Data source | full path |
| Model binding | model path (`@Path`) |
| Mapping line | `ERModelMapping/@ID.`, then `@Base`, then root descriptor |
| Model descriptor / field | name |

Component GUIDs survive both versioning and derivation, which is what makes the parent comparison
meaningful — of the 969 component ids in the sample base format, 966 reappear unchanged in the
derived one. A component that moved in the file still matches its counterpart, and the tree reports
the 32 additions and 16 modifications that *are* the customization instead of the several hundred
line movements that carry them.

GUIDs and paths are matched case-insensitively: casing is not stable across exports.

### Mapping lines across a derivation

Mapping lines are the exception: deriving a configuration reissues their ids *and* renames them —
D365 turns "Project Invoice" into "Project Invoice**Copier**" — so a parent and its child agree on
neither id nor name. Keyed on the id alone, a parent against its child matched nothing at all:
seven lines removed, seven added, and every binding underneath dragged along with them.

Two further identities are tried when the key finds no partner:

1. **The derivation link.** A derived line records its origin in `@Base`, and that reference *is*
   the parent line's own `ID.`. It is the format's own answer to the question, not a guess — and it
   pairs two siblings as well, since they name the same base.
2. **The model root plus direction** (`@DataContainerDescriptor`), for a line with no usable
   `@Base`. Weaker: the descriptor is absent on some lines entirely, and an import and an export
   line can map the same root, so the direction goes in with it.

A pairing is only taken when it is unambiguous — an identity claimed by two candidates is left
alone, because the bindings underneath would then be compared against the wrong line.

Mapping lines are also matched **as a set rather than a sequence**. A file lists them in GUID
order, which differs between two configurations and means nothing; an ordered match caps the result
at the longest common subsequence, which paired only three of the seven. Everything else keeps the
ordered match, because there the order *is* the structure — the sequence of components in a format
is the sequence the output is written in.

On the sample pair this takes the comparison from **+3826 −3825 ~1** to **+1 −0 ~58**, with all
seven lines paired and the rename reported rather than swallowed.

## What "Ignore version" is actually worth

Once the lines pair up, what dominates what is left is the model revision. A derived configuration
points at its own derived model, and that model's revision has nothing to do with the parent's, so
every data source naming a model enum reads as changed purely because `v259` became `v1`.

Two things are masked, and only these:

| | |
|---|---|
| `Model revision`, `Model version` | the whole value is the number, so there is nothing left to compare |
| `Detail` | a standalone `v123` is replaced, so `PrePrintLevel v259` and `PrePrintLevel v1` match while `ListCode_1 v259` and `ListCode_2 v1` still differ |

Nothing else is touched. A `v` glued to a name (`ListCode_v2`, `v2Name`) is part of the name, and
the configuration's own `Version`, `Public version` and `Number` are left alone.

On the sample parent-to-child pair the tree goes from **58 modified to 8** — the 50 version-only
data sources stop counting, and what remains is the renames, the model swap and the header.

**In the XML view it does next to nothing**, which is worth knowing before reaching for it. The
revision is masked inside `RevisionNumber="259"`, but on these files those lines differ in their
model GUID as well and are whole-line insertions rather than modified pairs, so there is nothing
for the mask to collapse: 13 798 changed lines with it off, the same with it on. Combined with
**Ignore GUIDs** it accounts for about 84 lines. The flag earns its place in the tree.

## What "Ignore GUIDs" is actually worth

It masks every GUID to a placeholder before comparing, so `Base="{A…},38"` against `Base="{B…},38"`
is unchanged while `,38` against `,29` still is not. Node identity is deliberately **not** masked —
doing so would make every component under a parent look alike and reduce the tree match to guessing
by position.

On the sample configurations the effect is smaller than the noise suggests:

| Pair | Changed lines, all | Changed lines, ids ignored |
|---|---|---|
| Format v25 → v29 | 396 | 390 |
| Mapping v13 → v16 | 436 | 436 |
| Child ↔ parent | 1962 | 1928 |

Only 34 of the child↔parent pair's 1962 changed lines are GUID-only, and the tree result does not
move at all — the derivation keeps component ids, so the differences it reports are real. The bulk
of the remaining noise in a parent comparison is the `Delta` block, which records each side's own
derivation and is unrelated between the two files.

## Comparisons it handles

- Two versions of one configuration — `322.395.13` against `322.395.16`
- A derived configuration against its base — the child's `@Base` names the parent's GUID and version
- Different configuration types — refused with an explanation rather than compared

## Layout

```
src/D365ERDiffTool/
  Diff/         Myers line diff, word diff, semantic tree build, tree diff
  ViewModels/   MainViewModel, TreeNodeViewModel
  Views/        MainWindow, TextDiffView, TreeDiffView
  Controls/     ChangeMap strip, DiffText inline renderer
  Converters/   Diff colours and small view helpers
  Services/     AppSettings (settings.json through WpfKit)
```

The dark theme is WpfKit's (`/WpfKit;component/Themes/Dark.xaml`), shared with the author's other
WPF tools; this tool's work went into it: a dark context menu and menu items, a dark `RichTextBox`,
a `TreeViewItem` template that settles its own selection colours, and overrides for the system
selection brushes. The stock templates paint selection with system colours that are light whatever
the application looks like, and the inactive pair — a selection in a control that has lost focus —
was unreadable. A fix to the theme goes into WpfKit, not into a copy here.

The exports are read by the
[D365KnowledgeBase.ERParser](https://www.nuget.org/packages/D365KnowledgeBase.ERParser) package,
which [SOG_D365ERAnalyzer](https://github.com/SogenOvitch/SOG_D365ERAnalyzer) uses too: one parser for both tools, so a fix to the
reader reaches both through a version bump. The format is documented in
[`docs/er-xml-schema.md`](https://github.com/SogenOvitch/SOG_D365ERAnalyzer/blob/main/docs/er-xml-schema.md)
in the Analyzer's repository — also shipped inside the package — which is the specification both tools
work from; the "schema doc §" references in the code point into it.

## Performance

The model mapping samples are 3.3 MB and 48 000 lines each.

| Step | Time |
|---|---|
| Read both files | ~16 ms |
| Line diff | ~10 ms |
| Parse both configurations | ~180 ms |
| Build and diff the trees | ~5 ms |

A Levenshtein table over 48 000 lines would be 2.3 billion cells, so the line diff is Myers' O(ND)
algorithm in its linear-space form, over line ids rather than strings. Word-level runs are computed
per row on first display, so only the rows actually scrolled past are ever tokenised. Both views
virtualise; the panes lay out at a fixed row width so the horizontal scrollbar does not jump as
rows are realised.

Expect roughly 300 MB resident for a pair of model mappings that size.

## Known limits

- Expanding a branch with thousands of children (a mapping line's `Bindings`, 2 705 in the sample)
  with **Changes only** off takes a moment the first time.
- The `Delta` section — the record of what a derived configuration changed relative to its base —
  is not surfaced in the tree. The resolved trees are compared instead, which is the same
  information arrived at more directly, but a delta-level view would name the operations.
- Label ids are shown raw rather than resolved through the embedded translations.

## License

MIT — see [LICENSE](LICENSE).
