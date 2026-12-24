using Wsr.Lab;

return args switch
{
    ["fonts", var folder, var output] => FontSheet.Run(folder, output),
    _ => Usage(),
};

static int Usage()
{
    Console.WriteLine("wsr-lab fonts <folder with ttf files> <output.png>");
    return 2;
}
