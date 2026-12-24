using Wsr.Lab;

return args switch
{
    ["fonts", var folder, var output] => FontSheet.Run(folder, output),
    ["ui", var output] => UiSheet.Run(output, 1f),
    ["ui", var output, var scale] => UiSheet.Run(output, float.Parse(scale)),
    _ => Usage(),
};

static int Usage()
{
    Console.WriteLine("wsr-lab fonts <folder with ttf files> <output.png>");
    Console.WriteLine("wsr-lab ui <output.png> [scale]");
    return 2;
}
