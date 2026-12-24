namespace Wsr.Core.Drawing;

/// <summary>The app's own icon set, all drawn in a 24 x 24 field. An id is a position in the list, so ids stay small numbers.</summary>
public static class Shapes
{
    private const float Pen = 2f;
    private static readonly List<Shape> All = new(64);

    public static readonly int
        ArrowUp = Filled("M12 2 L20 20 L12 15.5 L4 20 Z"),
        TriangleUp = Filled("M12 6 L20 18 L4 18 Z"),
        TriangleDown = Filled("M12 18 L4 6 L20 6 Z"),
        ChevronRight = Stroked("M9 5 L16 12 L9 19"),
        ChevronDown = Stroked("M5 9 L12 16 L19 9"),
        Check = Stroked("M5 12.5 L10 17.5 L19 7"),
        Cross = Stroked("M6 6 L18 18 M18 6 L6 18"),
        Plus = Stroked("M12 5 L12 19 M5 12 L19 12"),
        Minus = Stroked("M5 12 L19 12"),
        Heart = Filled("M12 21 C5 15.5 2 12 2 8 C2 5 4.3 3 7 3 C9.2 3 11 4.2 12 6 C13 4.2 14.8 3 17 3 C19.7 3 22 5 22 8 C22 12 19 15.5 12 21 Z"),
        Flag = Filled("M5 2 L7 2 L7 3.5 C10 2 13 5.5 20 3.5 L20 13.5 C13 15.5 10 12 7 13.5 L7 22 L5 22 Z"),
        Microphone = Stroked("M12 3 C10 3 9 4.3 9 6 L9 12 C9 13.7 10 15 12 15 C14 15 15 13.7 15 12 L15 6 C15 4.3 14 3 12 3 M5.5 11.5 C5.5 16 8 18.5 12 18.5 C16 18.5 18.5 16 18.5 11.5 M12 18.5 L12 22"),
        Gauge = Stroked("M4.5 18 C3 16 2.5 14.5 2.5 12.5 C2.5 7 7 3.5 12 3.5 C17 3.5 21.5 7 21.5 12.5 C21.5 14.5 21 16 19.5 18 M12 13.5 L16.5 8.5"),
        Keys = Stroked("M3 6 L21 6 L21 18 L3 18 Z M7 10 L7.1 10 M12 10 L12.1 10 M17 10 L17.1 10 M7.5 14.2 L16.5 14.2"),
        Shield = Stroked("M12 3 L20 6 L20 11.5 C20 16.5 16.5 19.8 12 21.5 C7.5 19.8 4 16.5 4 11.5 L4 6 Z"),
        Chat = Stroked("M4 5 L20 5 L20 16 L12 16 L7 20.5 L7 16 L4 16 Z"),
        Gear = Stroked("M12 8.5 C14 8.5 15.5 10 15.5 12 C15.5 14 14 15.5 12 15.5 C10 15.5 8.5 14 8.5 12 C8.5 10 10 8.5 12 8.5 M12 2.5 L12 5.5 M12 18.5 L12 21.5 M2.5 12 L5.5 12 M18.5 12 L21.5 12 M5.3 5.3 L7.4 7.4 M16.6 16.6 L18.7 18.7 M18.7 5.3 L16.6 7.4 M7.4 16.6 L5.3 18.7"),
        Wrench = Stroked("M20 7 C20.6 10.6 17.5 13.5 14 12.6 L7 19.8 C5 21.6 2.4 19 4.2 17 L11.4 10 C10.5 6.5 13.4 3.4 17 4 L14.2 6.9 L17.1 9.8 Z"),
        Trophy = Stroked("M7 4 L17 4 L17 10 C17 13 15 15 12 15 C9 15 7 13 7 10 Z M7 6 L3.5 6 C3.5 9.5 5 11 7.4 11.2 M17 6 L20.5 6 C20.5 9.5 19 11 16.6 11.2 M12 15 L12 19.5 M8 20.5 L16 20.5"),
        Fuel = Stroked("M4.5 20.5 L4.5 5 C4.5 4 5 3.5 6 3.5 L12 3.5 C13 3.5 13.5 4 13.5 5 L13.5 20.5 Z M7.5 7 L10.5 7 L10.5 10.5 L7.5 10.5 Z M13.5 12 L16 12 L16 17 C16 18.5 19 18.5 19 17 L19 8.5 L16.5 6"),
        Tyre = Stroked("M12 3 C17 3 21 7 21 12 C21 17 17 21 12 21 C7 21 3 17 3 12 C3 7 7 3 12 3 M12 8 C14.2 8 16 9.8 16 12 C16 14.2 14.2 16 12 16 C9.8 16 8 14.2 8 12 C8 9.8 9.8 8 12 8"),
        Wind = Stroked("M3 9 L14 9 C17.5 9 17.5 4 14 4 C12.6 4 11.8 4.7 11.5 5.7 M3 13.5 L18.5 13.5 C22 13.5 22 18.5 18.5 18.5 C17.1 18.5 16.3 17.8 16 16.8 M3 18 L11 18"),
        Drop = Filled("M12 2.5 C16 8 19 11.5 19 15 C19 19 16 21.5 12 21.5 C8 21.5 5 19 5 15 C5 11.5 8 8 12 2.5 Z"),
        Phone = Stroked("M7.5 2.5 L16.5 2.5 C17.5 2.5 18 3 18 4 L18 20 C18 21 17.5 21.5 16.5 21.5 L7.5 21.5 C6.5 21.5 6 21 6 20 L6 4 C6 3 6.5 2.5 7.5 2.5 Z M11 18.3 L13 18.3"),
        Warning = Stroked("M12 3.5 L22 20.5 L2 20.5 Z M12 10 L12 14.5 M12 17.3 L12 17.4"),
        Info = Stroked("M12 3 C17 3 21 7 21 12 C21 17 17 21 12 21 C7 21 3 17 3 12 C3 7 7 3 12 3 M12 11 L12 16.5 M12 7.5 L12 7.6"),
        Car = Stroked("M3.5 16.5 L3.5 12.5 L6 11 L8 7 L16 7 L18.5 11 L20.5 12.5 L20.5 16.5 Z M7 16.5 L7 18.5 M17 16.5 L17 18.5 M6 11 L18.5 11"),
        Play = Filled("M7 4 L20 12 L7 20 Z"),
        Eye = Stroked("M2.5 12 C5 7.5 8.2 5.5 12 5.5 C15.8 5.5 19 7.5 21.5 12 C19 16.5 15.8 18.5 12 18.5 C8.2 18.5 5 16.5 2.5 12 Z M12 9 C13.7 9 15 10.3 15 12 C15 13.7 13.7 15 12 15 C10.3 15 9 13.7 9 12 C9 10.3 10.3 9 12 9"),
        Drag = Filled("M8 5 L10 5 L10 7 L8 7 Z M14 5 L16 5 L16 7 L14 7 Z M8 11 L10 11 L10 13 L8 13 Z M14 11 L16 11 L16 13 L14 13 Z M8 17 L10 17 L10 19 L8 19 Z M14 17 L16 17 L16 19 L14 19 Z"),
        Search = Stroked("M10.5 4 C14.1 4 17 6.9 17 10.5 C17 14.1 14.1 17 10.5 17 C6.9 17 4 14.1 4 10.5 C4 6.9 6.9 4 10.5 4 M15.3 15.3 L20.5 20.5"),
        Trash = Stroked("M4 6.5 L20 6.5 M9 6.5 L9 3.5 L15 3.5 L15 6.5 M6 6.5 L7 20.5 L17 20.5 L18 6.5"),
        Copy = Stroked("M8.5 8.5 L20 8.5 L20 20 L8.5 20 Z M15.5 8.5 L15.5 4 L4 4 L4 15.5 L8.5 15.5"),
        Power = Stroked("M12 3 L12 11.5 M7 6 C4.7 7.6 3.5 9.8 3.5 12.5 C3.5 17.2 7.3 21 12 21 C16.7 21 20.5 17.2 20.5 12.5 C20.5 9.8 19.3 7.6 17 6"),
        Folder = Stroked("M3 19 L3 5 L9.5 5 L11.5 7.5 L21 7.5 L21 19 Z"),
        Stopwatch = Stroked("M12 6 C16.4 6 20 9.6 20 14 C20 18.4 16.4 22 12 22 C7.6 22 4 18.4 4 14 C4 9.6 7.6 6 12 6 M12 6 L12 2.5 M9 2.5 L15 2.5 M12 14 L15.5 10.5"),
        Bolt = Filled("M13.5 2 L4.5 13.5 L11 13.5 L9.5 22 L19.5 9.5 L12.8 9.5 Z"),
        Dot = Filled("M12 7 C14.8 7 17 9.2 17 12 C17 14.8 14.8 17 12 17 C9.2 17 7 14.8 7 12 C7 9.2 9.2 7 12 7 Z");

    public static int Count => All.Count;

    public static Shape ById(int id) => All[id];

    /// <summary>Adds a picture of one's own, filled or drawn with the pen of the other icons. Call it once, from a static field.</summary>
    public static int Add(string path, bool stroked = false) => stroked ? Stroked(path) : Filled(path);

    private static int Filled(string path) => Add(new Shape(path));

    private static int Stroked(string path) => Add(new Shape(path, Pen));

    private static int Add(Shape shape)
    {
        lock (All)
        {
            All.Add(shape);
            return All.Count - 1;
        }
    }
}
