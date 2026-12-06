namespace DccwPlus.Core.Colorimetry;

public sealed record ReferenceGamut(string Id, ColorPrimaries Primaries);
public sealed record StandardIlluminant(string Id, Chromaticity Chromaticity);

// Published reference gamuts and illuminants. Identifiers are language-independent.
public static class ColorStandards
{
    public static readonly Chromaticity D50 = new(0.34567, 0.35850);
    public static readonly Chromaticity D65 = new(0.31272, 0.32903);

    public static readonly ReferenceGamut Srgb = new("srgb", new(new(0.640, 0.330), new(0.300, 0.600), new(0.150, 0.060), D65));
    public static readonly ReferenceGamut AdobeRgb = new("adobe-rgb", new(new(0.640, 0.330), new(0.210, 0.710), new(0.150, 0.060), D65));
    public static readonly ReferenceGamut DciP3 = new("dci-p3", new(new(0.680, 0.320), new(0.265, 0.690), new(0.150, 0.060), new(0.3140, 0.3510)));
    public static readonly ReferenceGamut Ntsc = new("ntsc", new(new(0.670, 0.330), new(0.210, 0.710), new(0.140, 0.080), new(0.3100, 0.3160)));
    public static readonly ReferenceGamut Rec2020 = new("rec2020", new(new(0.708, 0.292), new(0.170, 0.797), new(0.131, 0.046), D65));

    public static IReadOnlyList<ReferenceGamut> Gamuts { get; } = [Srgb, AdobeRgb, DciP3, Ntsc, Rec2020];

    public static IReadOnlyList<StandardIlluminant> Illuminants { get; } =
    [
        new("D50", D50),
        new("D55", new(0.33242, 0.34743)),
        new("D65", D65),
        new("D75", new(0.29903, 0.31488)),
        new("D93", new(0.28315, 0.29711)),
        new("E", new(1.0 / 3, 1.0 / 3)),
        new("A", new(0.44758, 0.40745)),
        new("F2", new(0.37208, 0.37529)),
        new("F7", new(0.31292, 0.32933)),
        new("F11", new(0.38052, 0.37713)),
    ];
}
