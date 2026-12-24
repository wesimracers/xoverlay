using Wsr.App.Tools;

return args switch
{
    ["--bench", var folder] => Bench.Run(folder),
    _ => 0,
};
