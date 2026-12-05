using System;
using Avalonia;
using Avalonia.Media;

namespace PakForge.Views.Models;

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
    public static readonly Geometry Star = Geometry.Parse("M12,2 L15.09,8.26 L22,9.27 L17,14.14 L18.18,21.02 L12,17.77 L5.82,21.02 L7,14.14 L2,9.27 L8.91,8.26 Z");

    // Rich multi-layer filled vector icons for the directory tree (cached once, zero per-row allocation)
    private static readonly Lazy<IImage> RootPackageIcon = new(BuildRootPackageIcon);
    private static readonly Lazy<IImage> DefaultFolderIcon = new(BuildDefaultFolderIcon);
    private static readonly Lazy<IImage> ConfigFolderIcon = new(BuildConfigIcon);
    private static readonly Lazy<IImage> AudioFolderIcon = new(BuildAudioIcon);
    private static readonly Lazy<IImage> BlueprintsFolderIcon = new(BuildBlueprintsIcon);
    private static readonly Lazy<IImage> LocalizationFolderIcon = new(BuildLocalizationIcon);
    private static readonly Lazy<IImage> MaterialsFolderIcon = new(BuildMaterialsIcon);
    private static readonly Lazy<IImage> MoviesFolderIcon = new(BuildMoviesIcon);
    private static readonly Lazy<IImage> TexturesFolderIcon = new(BuildTexturesIcon);
    private static readonly Lazy<IImage> MeshesFolderIcon = new(BuildMeshesIcon);
    private static readonly Lazy<IImage> MapsFolderIcon = new(BuildMapsIcon);
    private static readonly Lazy<IImage> EffectsFolderIcon = new(BuildEffectsIcon);
    private static readonly Lazy<IImage> AnimationsFolderIcon = new(BuildAnimationsIcon);
    private static readonly Lazy<IImage> DataFolderIcon = new(BuildDataIcon);
    private static readonly Lazy<IImage> CharactersFolderIcon = new(BuildCharactersIcon);
    private static readonly Lazy<IImage> PluginsFolderIcon = new(BuildPluginsIcon);

    public static string ClassifyFolderKind(string? folderName, bool isRoot)
    {
        if (isRoot) return "Root";
        if (string.IsNullOrWhiteSpace(folderName)) return "Folder";

        var n = folderName.Trim().ToLowerInvariant();

        if (n is "config" or "settings" or "configs")
            return "Config";
        if (n is "audio" or "sound" or "sounds" or "wwiseaudio" or "music" or "sfx" or "vo" or "voice")
            return "Audio";
        if (n is "blueprints" or "blueprint" or "blueprinte" or "bp" or "bps")
            return "Blueprints";
        if (n is "localization" or "l10n" or "i18n" or "internationalization")
            return "Localization";
        if (n is "materials" or "material" or "shaders" or "materialinstances" or "mi")
            return "Materials";
        if (n is "movies" or "movie" or "videos" or "video" or "cinematics" or "media" or "cutscenes")
            return "Movies";
        if (n is "textures" or "texture" or "icons" or "ui" or "sprites" or "images" or "umg" or "hud")
            return "Textures";
        if (n is "meshes" or "mesh" or "models" or "model" or "staticmeshes" or "skeletalmeshes" or "geometry")
            return "Meshes";
        if (n is "maps" or "map" or "levels" or "level" or "tiledmaps" or "worlds")
            return "Maps";
        if (n is "effects" or "vfx" or "particles" or "niagara" or "fx")
            return "Effects";
        if (n is "animation" or "animations" or "animsequences" or "montages" or "blendspaces" or "skeletons" or "aimoffset" or "anims")
            return "Animations";
        if (n is "data" or "datatables" or "tables" or "stringtables" or "databases")
            return "Data";
        if (n is "characters" or "character" or "campers" or "slashers" or "survivors" or "killers" or "heroes" or "dbdcharacters")
            return "Characters";
        if (n is "plugins" or "dlc" or "mods")
            return "Plugins";

        return "Folder";
    }

    public static IImage GetFolderIcon(string? folderName, bool isRoot) => ClassifyFolderKind(folderName, isRoot) switch
    {
        "Root" => RootPackageIcon.Value,
        "Config" => ConfigFolderIcon.Value,
        "Audio" => AudioFolderIcon.Value,
        "Blueprints" => BlueprintsFolderIcon.Value,
        "Localization" => LocalizationFolderIcon.Value,
        "Materials" => MaterialsFolderIcon.Value,
        "Movies" => MoviesFolderIcon.Value,
        "Textures" => TexturesFolderIcon.Value,
        "Meshes" => MeshesFolderIcon.Value,
        "Maps" => MapsFolderIcon.Value,
        "Effects" => EffectsFolderIcon.Value,
        "Animations" => AnimationsFolderIcon.Value,
        "Data" => DataFolderIcon.Value,
        "Characters" => CharactersFolderIcon.Value,
        "Plugins" => PluginsFolderIcon.Value,
        _ => DefaultFolderIcon.Value
    };

    private static LinearGradientBrush MakeVerticalGradient(string topHex, string bottomHex) => new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(Color.Parse(topHex), 0),
            new GradientStop(Color.Parse(bottomHex), 1)
        ]
    };

    private static DrawingImage Wrap24(params Drawing[] drawings)
    {
        var group = new DrawingGroup();
        // Transparent 24x24 bounds anchor so every icon aligns identically
        group.Children.Add(new GeometryDrawing
        {
            Brush = Brushes.Transparent,
            Geometry = new RectangleGeometry(new Rect(0, 0, 24, 24))
        });
        foreach (var d in drawings)
            group.Children.Add(d);
        return new DrawingImage(group);
    }

    private static IImage BuildDefaultFolderIcon()
    {
        var backTab = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#B97E28"),
            Geometry = Geometry.Parse("M2,5.5 C2,4.4 2.9,3.5 4,3.5 H9.4 L11.6,5.8 H20 C21.1,5.8 22,6.7 22,7.8 V18.5 C22,19.6 21.1,20.5 20,20.5 H4 C2.9,20.5 2,19.6 2,18.5 Z")
        };
        var frontFlap = new GeometryDrawing
        {
            Brush = MakeVerticalGradient("#F4C96B", "#D89A34"),
            Geometry = Geometry.Parse("M2,8.4 C2,7.5 2.7,6.8 3.6,6.8 H20.4 C21.3,6.8 22,7.5 22,8.4 V18.5 C22,19.6 21.1,20.5 20,20.5 H4 C2.9,20.5 2,19.6 2,18.5 Z")
        };
        var topHighlight = new GeometryDrawing
        {
            Pen = new Pen(SolidColorBrush.Parse("#FCE3A6"), 0.8),
            Geometry = Geometry.Parse("M3.4,7.4 H20.6")
        };
        return Wrap24(backTab, frontFlap, topHighlight);
    }

    private static IImage BuildRootPackageIcon()
    {
        var topFace = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#7DD3FC"),
            Geometry = Geometry.Parse("M12,2 L21,7 L12,12 L3,7 Z")
        };
        var leftFace = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#0284C7"),
            Geometry = Geometry.Parse("M3,7 L12,12 L12,22 L3,17 Z")
        };
        var rightFace = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#0369A1"),
            Geometry = Geometry.Parse("M21,7 L12,12 L12,22 L21,17 Z")
        };
        return Wrap24(topFace, leftFace, rightFace);
    }

    private static IImage BuildConfigIcon()
    {
        var gear = new GeometryDrawing
        {
            Brush = MakeVerticalGradient("#A5B4FC", "#64748B"),
            Geometry = Geometry.Parse("M19.4,13.5 C19.5,13 19.5,12.5 19.5,12 C19.5,11.5 19.5,11 19.4,10.5 L21.4,9 C21.6,8.8 21.6,8.5 21.5,8.3 L19.6,5 C19.5,4.8 19.2,4.7 19,4.8 L16.6,5.8 C16.1,5.4 15.6,5.1 15,4.9 L14.6,2.4 C14.6,2.2 14.4,2 14.1,2 H10.3 C10,2 9.8,2.2 9.8,2.4 L9.4,4.9 C8.8,5.1 8.3,5.4 7.8,5.8 L5.4,4.8 C5.2,4.7 4.9,4.8 4.8,5 L2.9,8.3 C2.8,8.5 2.8,8.8 3,9 L5,10.5 C4.9,11 4.9,11.5 4.9,12 C4.9,12.5 4.9,13 5,13.5 L3,15 C2.8,15.2 2.8,15.5 2.9,15.7 L4.8,19 C4.9,19.2 5.2,19.3 5.4,19.2 L7.8,18.2 C8.3,18.6 8.8,18.9 9.4,19.1 L9.8,21.6 C9.8,21.8 10,22 10.3,22 H14.1 C14.4,22 14.6,21.8 14.6,21.6 L15,19.1 C15.6,18.9 16.1,18.6 16.6,18.2 L19,19.2 C19.2,19.3 19.5,19.2 19.6,19 L21.5,15.7 C21.6,15.5 21.6,15.2 21.4,15 Z")
        };
        var hole = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#0E131B"),
            Geometry = new EllipseGeometry(new Rect(8.8, 8.8, 6.4, 6.4))
        };
        return Wrap24(gear, hole);
    }

    private static IImage BuildAudioIcon()
    {
        var stem = new GeometryDrawing
        {
            Brush = MakeVerticalGradient("#FB7185", "#E11D48"),
            Geometry = Geometry.Parse("M9,17.2 V5.5 L20,3.2 V14.8 H18 V6.5 L11,8 V17.2 Z")
        };
        var note1 = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#FDA4AF"),
            Geometry = new EllipseGeometry(new Rect(4.5, 14.8, 6.2, 5.2))
        };
        var note2 = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#FB7185"),
            Geometry = new EllipseGeometry(new Rect(13.8, 12.6, 6.2, 5.2))
        };
        return Wrap24(stem, note1, note2);
    }

    private static IImage BuildBlueprintsIcon()
    {
        var card = new GeometryDrawing
        {
            Brush = MakeVerticalGradient("#38BDF8", "#0369A1"),
            Geometry = new RectangleGeometry(new Rect(2.5, 3.5, 19, 17), 3.5, 3.5)
        };
        var wire = new GeometryDrawing
        {
            Pen = new Pen(SolidColorBrush.Parse("#E0F2FE"), 1.5),
            Geometry = Geometry.Parse("M6.5,9 H11.5 L13.5,14.5 H17.5 M6.5,15 H10.5")
        };
        var nodes = new GeometryDrawing
        {
            Brush = Brushes.White,
            Geometry = Geometry.Parse("M5.5,7.5 H8 V10.5 H5.5 Z M16,13 H18.5 V16 H16 Z M5.5,13.5 H8 V16.5 H5.5 Z")
        };
        return Wrap24(card, wire, nodes);
    }

    private static IImage BuildLocalizationIcon()
    {
        var sphere = new GeometryDrawing
        {
            Brush = MakeVerticalGradient("#60A5FA", "#1D4ED8"),
            Geometry = new EllipseGeometry(new Rect(2.5, 2.5, 19, 19))
        };
        var lines = new GeometryDrawing
        {
            Pen = new Pen(SolidColorBrush.Parse("#BAE6FD"), 1.15),
            Geometry = Geometry.Parse("M3,12 H21 M5.2,7.5 H18.8 M5.2,16.5 H18.8 M12,2.5 C15.2,6.2 15.2,17.8 12,21.5 C8.8,17.8 8.8,6.2 12,2.5")
        };
        return Wrap24(sphere, lines);
    }

    private static IImage BuildMaterialsIcon()
    {
        var orb = new GeometryDrawing
        {
            Brush = MakeVerticalGradient("#94A3B8", "#334155"),
            Geometry = new EllipseGeometry(new Rect(2.5, 2.5, 19, 19))
        };
        var grid = new GeometryDrawing
        {
            Pen = new Pen(SolidColorBrush.Parse("#64748B"), 0.9),
            Geometry = Geometry.Parse("M3.2,12 H20.8 M12,2.8 C15.4,6.5 15.4,17.5 12,21.2 C8.6,17.5 8.6,6.5 12,2.8 M5.5,7.5 H18.5 M5.5,16.5 H18.5")
        };
        var specular = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#E2E8F0"),
            Geometry = new EllipseGeometry(new Rect(6.5, 5.5, 4.5, 3.2))
        };
        return Wrap24(orb, grid, specular);
    }

    private static IImage BuildMoviesIcon()
    {
        var body = new GeometryDrawing
        {
            Brush = MakeVerticalGradient("#475569", "#1E293B"),
            Geometry = new RectangleGeometry(new Rect(3, 8.5, 18, 12.5), 2, 2)
        };
        var topBar = new GeometryDrawing
        {
            Brush = MakeVerticalGradient("#F43F5E", "#BE123C"),
            Geometry = Geometry.Parse("M3,6.5 C3,5.4 3.9,4.5 5,4.5 H19 C20.1,4.5 21,5.4 21,6.5 V9 H3 Z")
        };
        var stripes = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#FFE4E6"),
            Geometry = Geometry.Parse("M6,4.5 H8.5 L7,9 H4.5 Z M11.5,4.5 H14 L12.5,9 H10 Z M17,4.5 H19.5 L18,9 H15.5 Z")
        };
        var play = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#F8FAFC"),
            Geometry = Geometry.Parse("M10,12 L15.5,14.8 L10,17.6 Z")
        };
        return Wrap24(body, topBar, stripes, play);
    }

    private static IImage BuildTexturesIcon()
    {
        var frame = new GeometryDrawing
        {
            Brush = MakeVerticalGradient("#34D399", "#059669"),
            Geometry = new RectangleGeometry(new Rect(2.5, 3.5, 19, 17), 3, 3)
        };
        var mountain = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#064E3B"),
            Geometry = Geometry.Parse("M4.2,18.5 L9.5,11.8 L13.2,15.6 L16.2,12.8 L19.8,18.5 Z")
        };
        var sun = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#FEF08A"),
            Geometry = new EllipseGeometry(new Rect(14.5, 6.2, 3.6, 3.6))
        };
        return Wrap24(frame, mountain, sun);
    }

    private static IImage BuildMeshesIcon()
    {
        var top = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#FDBA74"),
            Geometry = Geometry.Parse("M12,2.5 L20.5,7.2 L12,12 L3.5,7.2 Z")
        };
        var left = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#EA580C"),
            Geometry = Geometry.Parse("M3.5,7.2 L12,12 L12,21.5 L3.5,16.8 Z")
        };
        var right = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#C2410C"),
            Geometry = Geometry.Parse("M20.5,7.2 L12,12 L12,21.5 L20.5,16.8 Z")
        };
        return Wrap24(top, left, right);
    }

    private static IImage BuildMapsIcon()
    {
        var left = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#34D399"),
            Geometry = Geometry.Parse("M3,5.5 L9,3.2 V18.5 L3,20.8 Z")
        };
        var mid = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#059669"),
            Geometry = Geometry.Parse("M9,3.2 L15,5.5 V20.8 L9,18.5 Z")
        };
        var right = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#10B981"),
            Geometry = Geometry.Parse("M15,5.5 L21,3.2 V18.5 L15,20.8 Z")
        };
        return Wrap24(left, mid, right);
    }

    private static IImage BuildEffectsIcon()
    {
        var bigStar = new GeometryDrawing
        {
            Brush = MakeVerticalGradient("#F0ABFC", "#C026D3"),
            Geometry = Geometry.Parse("M11,2 L13.3,8.7 L20,11 L13.3,13.3 L11,20 L8.7,13.3 L2,11 L8.7,8.7 Z")
        };
        var smallStar = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#FDE047"),
            Geometry = Geometry.Parse("M18.5,14.5 L19.5,17.2 L22,18.2 L19.5,19.2 L18.5,22 L17.5,19.2 L15,18.2 L17.5,17.2 Z")
        };
        return Wrap24(bigStar, smallStar);
    }

    private static IImage BuildAnimationsIcon()
    {
        var diamond = new GeometryDrawing
        {
            Brush = MakeVerticalGradient("#5EEAD4", "#0D9488"),
            Geometry = Geometry.Parse("M12,2.5 L21.5,12 L12,21.5 L2.5,12 Z")
        };
        var inner = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#CCFBF1"),
            Geometry = Geometry.Parse("M12,7.5 L16.5,12 L12,16.5 L7.5,12 Z")
        };
        return Wrap24(diamond, inner);
    }

    private static IImage BuildDataIcon()
    {
        var body = new GeometryDrawing
        {
            Brush = MakeVerticalGradient("#818CF8", "#4338CA"),
            Geometry = Geometry.Parse("M4,6.5 V18 C4,20 7.6,21.5 12,21.5 C16.4,21.5 20,20 20,18 V6.5 Z")
        };
        var topCap = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#A5B4FC"),
            Geometry = new EllipseGeometry(new Rect(4, 3.5, 16, 6))
        };
        var rings = new GeometryDrawing
        {
            Pen = new Pen(SolidColorBrush.Parse("#C7D2FE"), 1.1),
            Geometry = Geometry.Parse("M4.2,11.8 C6,13.6 18,13.6 19.8,11.8 M4.2,15.6 C6,17.4 18,17.4 19.8,15.6")
        };
        return Wrap24(body, topCap, rings);
    }

    private static IImage BuildCharactersIcon()
    {
        var head = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#DDD6FE"),
            Geometry = new EllipseGeometry(new Rect(8, 3, 8, 8))
        };
        var shoulders = new GeometryDrawing
        {
            Brush = MakeVerticalGradient("#A78BFA", "#7C3AED"),
            Geometry = Geometry.Parse("M4,20.5 C4,15.8 7.6,12.8 12,12.8 C16.4,12.8 20,15.8 20,20.5 Z")
        };
        return Wrap24(head, shoulders);
    }

    private static IImage BuildPluginsIcon()
    {
        var tile = new GeometryDrawing
        {
            Brush = MakeVerticalGradient("#C084FC", "#7E22CE"),
            Geometry = new RectangleGeometry(new Rect(3, 3, 18, 18), 4, 4)
        };
        var bolt = new GeometryDrawing
        {
            Brush = SolidColorBrush.Parse("#FDE68A"),
            Geometry = Geometry.Parse("M13.2,5.5 L7.5,13 H12 L10.8,18.5 L16.5,11 H12 Z")
        };
        return Wrap24(tile, bolt);
    }
}
