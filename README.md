# D365ERDiffTool

Compares two exported D365 Finance & Operations **Electronic Reporting** configuration XML files —
two versions of the same configuration, or a derived configuration against the base it was built
from.

WPF, .NET 8, MVVM. One package:
[D365KnowledgeBase.ERParser](https://www.nuget.org/packages/D365KnowledgeBase.ERParser), which reads the exports.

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
| Mapping line | `ERModelMapping/@ID.` |
| Model descriptor / field | name |

Component GUIDs survive both versioning and derivation, which is what makes the parent comparison
meaningful — of the 969 component ids in the sample base format, 966 reappear unchanged in the
derived one. A component that moved in the file still matches its counterpart, and the tree reports
the 32 additions and 16 modifications that *are* the customization instead of the several hundred
line movements that carry them.

GUIDs and paths are matched case-insensitively: casing is not stable across exports.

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
  Themes/       Dark.xaml
```

`Themes/Dark.xaml` is the shared Sogen theme, and this tool's work added to it: a dark context
menu and menu items, a dark `RichTextBox`, a `TreeViewItem` template that settles its own selection
colours, and overrides for the system selection brushes. The stock templates paint selection with
system colours that are light whatever the application looks like, and the inactive pair — a
selection in a control that has lost focus — was unreadable. Keep it in step with the copy in
`OneDrive - Sogen\SOGEN\C# WPF\Dark.xaml`.

The exports are read by the
[D365KnowledgeBase.ERParser](https://www.nuget.org/packages/D365KnowledgeBase.ERParser) package,
which [SOG_D365ERAnalyzer](../SOG_D365ERAnalyzer) uses too: one parser for both tools, so a fix to the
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
