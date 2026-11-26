## Core Mesh Functionality

- [x] Object Translate/Rotate/Scale
- [x] Snap to Grid/Snap To Angle
- [x] World vs Local Space Transform Gizmo

### Core Selection Mechanics

- [x] Select
- [x] Shift + Select
- [ ] Select All
- [ ] Select None
- [ ] Invert Selection (on each mesh with component selection, or all unselected meshes in Object mode)
- [ ] Lasso Select

### Vertex Mesh Ops

- [ ] Delete Vertex
  - Deletes that vertex, all of its outgoing edges, and all faces that rely on those edges.
- [ ] Merge Vertex
  - Must be performed on same Mesh (avoids non-manifoldness)
  - Settings:
    - Merge at: First/Last/Centroid
- [ ] Bevel Vertex
  - Bevels all vertices independently when N vertices are selected. Can work on multiple meshes.
  - Settings:
    - Bevel Size Modes: Grid, Absolute (When Absolute is specified, additional float spinbox is given)
    - TODO: Need to come up with a policy for how bevels should be applied to multiple vertices in close proximity

### Vertex Selection

- [ ] Grow Selection
- [ ] Shrink Selection
- [ ] Select Loop

## User Interface

### File Menu

- [x] File -> New
- [x] File -> Open...
- [x] File -> Save
- [x] File -> Save As...
- [x] File -> Quit

### Edit Menu

- [x] Undo <operation>
- [x] Redo <operation>

### Settings Menu

- [x] Keybindings...
- [ ] Preferences...
