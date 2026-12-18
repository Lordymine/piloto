// Windows extended keys: the INPUT bytes handed to SendInput.
namespace Piloto.Tests;
/// <summary>
/// The INPUT bytes handed to SendInput mark the navigation keys as extended.
/// </summary>
internal static partial class Scenarios
{
    static void ExtendedKeys()
    {
        var sent = new List<byte[]>();
        (int vk, uint flags)[] Events()
        {
            var e = sent.Select(b => ((int)BitConverter.ToUInt16(b, 8), BitConverter.ToUInt32(b, 12))) .ToArray();
            sent.Clear();
            return e;
        }
        Native.Recorder = input => { sent.Add(input.ToArray()); return 1; };
        try
        {
            Native.Press("shift+home");
            Check(Events().SequenceEqual([(16, 0u), (36, 1u), (36, 3u), (16, 2u)]), "shift+home");
            Native.Press("ctrl+shift+left");
            Check(Events().SequenceEqual([(17, 0u), (16, 0u), (37, 1u), (37, 3u), (16, 2u), (17, 2u)]), "ctrl+shift+left");
            foreach (var (name, vk) in new[] { ("pageup", 33), ("pagedown", 34), ("end", 35), ("home", 36), ("left", 37), ("up", 38),
                ("right", 39), ("down", 40), ("delete", 46) })
            {
                Native.Press(name);
                Check(Events().SequenceEqual([(vk, 1u), (vk, 3u)]), name);
            }
            // Main keyboard keys and typed text keep their existing flags.
            foreach (var (name, vk) in new[] { ("enter", 13), ("a", 65) })
            {
                Native.Press(name);
                Check(Events().SequenceEqual([(vk, 0u), (vk, 2u)]), name);
            }
            Native.Type("!%&'(");
            foreach (var (vk, flags) in Events()) Check(vk == 0 && (flags == 4 || flags == 6), "typed text");
        }
        finally { Native.Recorder = null; }
    }
}
