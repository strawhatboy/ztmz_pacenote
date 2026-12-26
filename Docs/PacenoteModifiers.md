# Prefix and suffix modifiers

In the WPF, Avalonia and VS Code roadbook editors, each outlined card contains
one main call. The small icons on the left play before it, and the ones on the
right play after it. Each stack plays from top to bottom.

```text
@modifiers
120,caution\5_left/dont_cut/tightens_to_2,care\4_right/long
210,brake\caution\3_left/cut
```

At 120 metres the first card reads `caution`, `5_left`, `dont_cut`, then
`tightens_to_2`. The next card reads `care`, `4_right`, then `long`.

## Editing

- Drag a modifier onto the left or right half of the main icon. The preview shows
  which side will receive it. Repeat to add another modifier to that stack.
- Drop at the outer edge or in a gap to insert a standalone call. Drag an
  existing small icon there to detach it.
- Move the main icon to move the whole group. Delete a small icon to remove
  just that modifier. Deleting the main call leaves its modifiers as standalone calls.
- When typing, use `\` between prefixes and the main call, then `/` before
  each suffix. Use commas between independent calls. Separators inside
  spoken text after `>` and comments after `#` have no grouping effect.

## Roadbook dashboard

During playback, the roadbook dashboard keeps each turn and its small icons
together in both the current row and history. The main call stays in the
middle. With labels enabled, the caption follows the spoken order. Scripts
without the switch and live game calls retain their original layout.

## Compatibility

The first attachment adds `@modifiers` before the first distance row.
One undo reverses both changes. The switch takes no value. It goes on its own line and
applies to the entire file, including earlier uses of `/`. Review old slash
groups after enabling it and use commas for calls that should remain separate.
The previous standalone comment `# ztmz:modifiers=1` still enables grouping.
Opening an unflagged script leaves its existing layout and playback intact.

Older versions of ZTMZ may skip calls linked with `\`. Before sharing a file
with someone using an older version, use a copy with standalone calls in the
same order, for example `120,caution,5_left/dont_cut/tightens_to_2`. Omit the
directive from that copy.
