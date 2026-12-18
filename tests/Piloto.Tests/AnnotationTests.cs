using Piloto.Actions;
namespace Piloto.Tests;
/// <summary>
/// Label placement, the annotation batch and drawing the marks in the design's accent color (block "annotations").
/// </summary>
internal static partial class Scenarios
{
    static void Annotations()
    {
        var size = new Size(800, 600);
        foreach (int x in new[] { 0, 400, 799 })
            foreach (int y in new[] { 0, 300, 599 })
            {
                var (box, below) = LabelLayout.Place(size, new(x, y), new(200, 60), true);
                Check(box.Left >= 8 && box.Top >= 8 && box.Right <= 792 && box.Bottom <= 592, "label margin");
                Check(below == (y == 0) && !box.Contains(x, y), "label orientation");
            }
        Plan[] marks = [new("linha", "", 100, 100, 300, 300), new("caixa", "", 600, 500, 200, 250), new("legenda", "Salvar", 960, 80)];
        var group = System.Text.Json.Nodes.JsonNode.Parse(
            """[{"action":"line","x":100,"y":100,"w":300,"h":300},{"action":"box","x":600,"y":500,"w":200,"h":250},{"action":"label","text":"Salvar","x":960,"y":80}]""");
        Check(StepRules.Validate(group).Length == 3, "multiple annotations");
        using var image = Annotation.Render(size, marks);
        // Marks in the design accent (#5EEAD4) instead of the old blue.
        static bool Accent(Color c, int tolerance = 0) => Math.Abs(c.R - 94) <= tolerance && Math.Abs(c.G - 234) <= tolerance
            && Math.Abs(c.B - 212) <= tolerance;
        Check(Accent(image.GetPixel(200, 150)) && image.GetPixel(200, 150).A == 255 && image.GetPixel(100, 236).A == 0, "diagonal");
        Check(image.GetPixel(550, 380).A == 24 && Accent(image.GetPixel(550, 380), 12) && Accent(image.GetPixel(480, 380)), "box fill");
        Check(image.GetPixel(768, 56).B > 180 && image.GetPixel(768, 44).A == 0, "tip");
        image.Save("obj/annotations.png");
    }
}

