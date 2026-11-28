using Avalonia.Media;

namespace PakForge.Models;

public static class IconCatalog
{
    public static readonly Geometry Cube = Geometry.Parse("M12,2 L21,7 L21,17 L12,22 L3,17 L3,7 Z M12,12 L21,7 M12,12 L3,7 M12,12 L12,22");
    public static readonly Geometry Map = Geometry.Parse("M9,3 L3,6 L3,21 L9,18 L15,21 L21,18 L21,3 L15,6 Z M9,3 L9,18 M15,6 L15,21");
    public static readonly Geometry Layers = Geometry.Parse("M12,2 L2,7 L12,12 L22,7 Z M2,12 L12,17 L22,12 M2,17 L12,22 L22,17");
    public static readonly Geometry Globe = Geometry.Parse("M12,2 A10,10 0 1,0 22,12 A10,10 0 0,0 12,2 Z M2,12 L22,12 M12,2 C15,6 15,18 12,22 C9,18 9,6 12,2");
    public static readonly Geometry Code = Geometry.Parse("M8,6 L2,12 L8,18 M16,6 L22,12 L16,18 M14,4 L10,20");
    public static readonly Geometry Image = Geometry.Parse("M4,4 H20 V20 H4 Z M4,16 L9,11 L13,15 L16,12 L20,16 M9,8 A1.5,1.5 0 1,0 9,11 A1.5,1.5 0 1,0 9,8");
    public static readonly Geometry Audio = Geometry.Parse("M9,18 V5 L21,3 V16 M6,18 A3,3 0 1,0 9,18 M18,16 A3,3 0 1,0 21,16");
    public static readonly Geometry File = Geometry.Parse("M6,2 H14 L20,8 V22 H6 Z M14,2 V8 H20");
    public static readonly Geometry Folder = Geometry.Parse("M3,6 C3,4.9 3.9,4 5,4 H10 L12,6 H19 C20.1,6 21,6.9 21,8 V18 C21,19.1 20.1,20 19,20 H5 C3.9,20 3,19.1 3,18 Z");
    public static readonly Geometry Lock = Geometry.Parse("M7,11 V7 A5,5 0 0,1 17,7 V11 M5,11 H19 V21 H5 Z");
}
