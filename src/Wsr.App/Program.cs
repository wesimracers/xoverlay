using Wsr.App.Tools;

try
{
    return args switch
    {
        ["--bench", var folder] => Bench.Run(folder),
        _ => 0,
    };
}
catch (Exception error) when (args is ["--bench", ..])
{
    File.WriteAllText(Path.Combine(args[1], "error.txt"), error.ToString());
    return 1;
}
