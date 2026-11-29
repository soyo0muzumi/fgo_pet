using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace DeskDrawerPreview;

internal sealed record Sprite(string Id, string File, int[] Rect);
internal sealed record Slot(string Id, int[] Rect);
internal sealed record Prop(string Id, string Name, string Preview);
internal sealed record Face(Sprite[] Layers, Slot[] Slots, int[] Handle);
internal sealed record Catalog(string Schema, int[] Open, int[] Closed, int DragOutDip,
    Prop[] Props, Dictionary<string, Face> Sides, Dictionary<string, string> Sha256);

internal sealed class DrawerAssets
{
    internal Catalog Catalog { get; }
    private readonly Dictionary<string, BitmapImage> _images = [];
    internal BitmapImage this[string key] => _images[key];

    internal DrawerAssets(string root)
    {
        Catalog = JsonSerializer.Deserialize<Catalog>(File.ReadAllBytes(Path.Combine(root,"deskDrawerVAssets.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new InvalidDataException("CATALOG");
        if (Catalog.Schema != "desk-drawer-v-design/1" || !Catalog.Open.SequenceEqual(new[] {220,560})
            || !Catalog.Closed.SequenceEqual(new[] {36,110}) || Catalog.DragOutDip != 36)
            throw new InvalidDataException("GEOMETRY");
        var ids = new[] {"focus","todo","chat","journal","settings"};
        if (!Catalog.Props.Select(p => p.Id).SequenceEqual(ids)) throw new InvalidDataException("PROPS");
        foreach (var face in new[] {Catalog.Sides["left"], Catalog.Sides["right"]})
        {
            if (!face.Slots.Select(s => s.Id).SequenceEqual(ids)) throw new InvalidDataException("SLOTS");
            foreach (var layer in face.Layers)
            {
                var image = Load(root, layer.File);
                if (layer.Rect.Length != 4 || image.PixelWidth != 2*layer.Rect[2] || image.PixelHeight != 2*layer.Rect[3])
                    throw new InvalidDataException("SPRITE_SIZE");
            }
        }
        foreach (var p in Catalog.Props) Load(root, p.Preview);
    }

    private BitmapImage Load(string root, string file)
    {
        if (_images.TryGetValue(file, out var image)) return image;
        string basename = Path.GetFileName(file);
        if (file != "layers/" + basename || !basename.EndsWith(".png",StringComparison.Ordinal)
            || basename.Any(c => !char.IsAsciiLetterLower(c) && c != '-' && c != '.'))
            throw new InvalidDataException("RESOURCE_NAME");
        var bytes = File.ReadAllBytes(Path.Combine(root,"layers",basename));
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)),Catalog.Sha256[file],StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("RESOURCE_HASH");
        using var stream = new MemoryStream(bytes);
        image = new BitmapImage();
        image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = stream; image.EndInit();
        image.Freeze(); _images.Add(file,image);
        return image;
    }
}
