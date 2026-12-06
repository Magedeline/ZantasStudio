# Zantas Studio

Mount Zantas (launcher / mod manager) and Topo (map editor) in one Windows app.
WinForms is the shell; Topo's map canvas is drawn with MonoGame (DirectX 11) inside a WinForms control.

## Build

    dotnet build                     # with Topo's AI features
    dotnet build -p:TopoAi=false     # no AI code in the exe

Needs `..\MT_Zenith` and `..\MountZantas` next to this folder: their source is compiled in place (linked), so
both apps keep building and releasing on their own.

## Layout

- `Program.cs` starts the Mount Zantas window. `--map x.bin [--room r]` opens straight into the editor;
  `--topo <args>` and `--zantas <args>` run either app's own command line.
- `EditorPage.cs`: the Topo page of the main menu hosts Topo's main window (instead of launching Topo.exe),
  with Mount Zantas's map picker beside it (maps inside mod zips too).
- `Gpu/MonoGameControl.cs`: a WinForms control with its own MonoGame GraphicsDevice; falls back to GDI+ when
  no D3D11 device can be made.
- `Topo/MapCanvasControl.cs`: fork of Topo's canvas. Rooms, tiles, sprites, triggers and entity boxes are drawn
  on the GPU; text, dashed overlays and Lönn-plugin entity art stay GDI+ on a transparent overlay. Keep the rest
  of this file in step with `MT_Zenith/MapCanvasControl.cs`.

## Topo on its own (MonoGame canvas)

`TopoGpu/` builds Topo by itself with the MonoGame (DirectX) map canvas, no Mount Zantas needed:

    dotnet build TopoGpu\TopoGpu.csproj                  Topo + AI
    dotnet build TopoGpu\TopoGpu.csproj -p:TopoAi=false  standard edition

It compiles Topo's source from the MT_Zenith repo and swaps in the forked canvas; it falls back to GDI+ if no DirectX device can be made.
