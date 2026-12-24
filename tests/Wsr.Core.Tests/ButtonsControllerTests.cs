using Wsr.Core.Buttons;

namespace Wsr.Core.Tests;

/// <summary>Reports of wheels and boxes, and which box is which.</summary>
public sealed class ButtonsControllerTests
{
    private static string Read(ControllerReports reports, params byte[] report) => Read(reports, late: false, report);

    private static string Read(ControllerReports reports, bool late, params byte[] report)
    {
        var changes = new List<(int, InputChange)>();
        reports.Read(report, late, changes);
        return string.Join(' ', changes.Select(change => change.Item1 + change.Item2 switch { InputChange.Down => "+", InputChange.WasDown => "=", InputChange.Unclear => "?", _ => "-" }));
    }

    /// <summary>Two bytes of axes in front, then the buttons one bit each.</summary>
    private static ControllerReports Wheel(int buttons, byte id = 0)
    {
        var reports = new ControllerReports();
        for (var i = 0; i < buttons; i++) reports.AddButton(id, 3 + ((buttons + 7) / 8), 24 + i, i + 1);
        return reports;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    [InlineData(128)]
    [InlineData(300)]
    public void Every_pulse_gives_exactly_one_press_and_one_release(int buttons)
    {
        var reports = Wheel(buttons);
        var report = new byte[3 + ((buttons + 7) / 8)];
        Assert.Equal("", Read(reports, report));
        for (var button = 1; button <= buttons; button++)
        {
            var at = 24 + button - 1;
            report[1]++;                                        // the axis never rests
            report[at / 8] |= (byte)(1 << (at % 8));
            Assert.Equal($"{button}+", Read(reports, report));
            report[1]++;
            Assert.Equal("", Read(reports, report));
            report[at / 8] = 0;
            Assert.Equal($"{button}-", Read(reports, report));
        }
    }

    [Fact]
    public void All_buttons_at_once_are_no_problem()
    {
        var reports = Wheel(200);
        var report = new byte[28];
        Read(reports, report);
        report.AsSpan(3).Fill(0xFF);
        Assert.Equal(string.Join(' ', Enumerable.Range(1, 200).Select(button => $"{button}+")), Read(reports, report));
        report.AsSpan(3).Clear();
        Assert.Equal(200, Read(reports, report).Split(' ').Length);
    }

    [Fact]
    public void Switches_that_are_on_at_the_start_are_known_but_not_pressed()
    {
        var reports = Wheel(8);
        Assert.Equal("3=", Read(reports, 0, 0, 0, 0b0000_0100));
        Assert.Equal("5+", Read(reports, 0, 0, 0, 0b0001_0100));
        Assert.Equal("3- 5-", Read(reports, 0, 0, 0, 0));
        reports.Forget();       // the plug was out, and meanwhile somebody moved a switch
        Assert.Equal("1=", Read(reports, 0, 0, 0, 1));
    }

    [Fact]
    public void A_box_that_is_silent_until_it_is_used_does_not_lose_its_first_press()
    {
        Assert.Equal("4+", Read(Wheel(8), late: true, 0, 0, 0, 0b0000_1000));
        Assert.Equal("2? 4?", Read(Wheel(8), late: true, 0, 0, 0, 0b0000_1010));    // one of them is a switch that was on
    }

    [Fact]
    public void Reports_with_different_numbers_are_never_compared_with_each_other()
    {
        var reports = new ControllerReports();
        reports.AddButton(1, 2, 8, 1);
        reports.AddButton(2, 2, 8, 9);
        Read(reports, 1, 0);
        Read(reports, 2, 0);
        Assert.Equal("1+", Read(reports, 1, 1));
        Assert.Equal("", Read(reports, 2, 0));
        Assert.Equal("", Read(reports, 1, 1));
        Assert.Equal("", Read(reports, 7, 1));      // unknown number
        Assert.Equal("", Read(reports, 1));         // half a report
        Assert.Equal("9+", Read(reports, 2, 1));
        Assert.Equal("1-", Read(reports, 1, 0));
    }

    [Theory]
    [InlineData(0, 7, 15)]          // eight directions from 0, 15 = centred
    [InlineData(1, 8, 0)]           // eight directions from 1, 0 = centred (Xbox)
    public void A_hat_presses_up_to_two_directions(int min, int max, int centred)
    {
        var reports = new ControllerReports();
        reports.AddHat(0, 3, 12, 4, min, max, 0);
        string Move(int value) => Read(reports, 0, (byte)(value << 4), 0);
        Assert.Equal("", Move(centred));
        Assert.Equal("1000+", Move(min));                   // up
        Assert.Equal("1001+", Move(min + 1));               // up and right
        Assert.Equal("1000-", Move(min + 2));               // right
        Assert.Equal("1001- 1002+", Move(min + 4));         // straight to down
        Assert.Equal("1002- 1003+", Move(min + 6));
        Assert.Equal("1003-", Move(centred));
    }

    [Fact]
    public void A_hat_with_four_directions_has_no_diagonals()
    {
        var reports = new ControllerReports();
        reports.AddHat(0, 2, 8, 4, 0, 3, 1);
        Assert.Equal("", Read(reports, 0, 15));
        Assert.Equal("1004+", Read(reports, 0, 0));
        Assert.Equal("1004- 1005+", Read(reports, 0, 1));
        Assert.Equal("1005- 1006+", Read(reports, 0, 2));
        Assert.Equal("1006- 1007+", Read(reports, 0, 3));
    }

    [Fact]
    public void A_box_that_describes_itself_wrongly_does_not_stop_the_others()
    {
        var reports = new ControllerReports();
        reports.AddHat(0, 2, 14, 4, 0, 7, 0);       // reaches over the end of the report
        reports.AddHat(0, 2, 8, 32, 0, 7, 0);
        reports.AddHat(0, 2, 8, 4, 7, 0, 0);
        reports.AddButton(0, 2, 8, 600);
        Assert.Equal((0, ""), (reports.Count, Read(reports, 0, 0xFF)));
    }

    // ---- which box is which ----

    private static FoundDevice Box(string port, string serial = "", string model = "Arduino Leonardo") => new($@"\\?\hid#vid_2341&pid_8036&mi_02#{port}#{{4d1e55b2}}", 0x2341, 0x8036, serial, model);

    private static string Who(IReadOnlyList<InputDevice> known, params FoundDevice[] present)
    {
        var match = DeviceMatcher.Match(known, present);
        return string.Join(' ', present.Select(device => match.GetValueOrDefault(device)?.Id ?? "?"));
    }

    private static List<InputDevice> Known(params FoundDevice[] devices)
    {
        var known = new List<InputDevice>();
        foreach (var device in devices) known.Add(DeviceMatcher.NewEntry(known, device));
        return known;
    }

    [Fact]
    public void Two_equal_boxes_are_told_apart_by_their_port_and_get_names_of_their_own()
    {
        var known = Known(Box("7&a"), Box("7&b"));
        Assert.Equal(["Arduino Leonardo", "Arduino Leonardo 2"], known.Select(entry => entry.Name));
        Assert.Equal("arduino-leonardo arduino-leonardo-2", Who(known, Box("7&a"), Box("7&b")));
        Assert.Equal("arduino-leonardo-2 arduino-leonardo", Who(known, Box("7&b"), Box("7&a")));
    }

    [Fact]
    public void A_single_box_is_found_again_in_another_port() => Assert.Equal("arduino-leonardo", Who(Known(Box("7&a")), Box("7&x")));

    [Fact]
    public void One_moved_box_of_two_is_the_one_that_is_left() => Assert.Equal("arduino-leonardo-2 arduino-leonardo", Who(Known(Box("7&a"), Box("7&b")), Box("7&x"), Box("7&a")));

    [Fact]
    public void Two_moved_equal_boxes_are_not_guessed() => Assert.Equal("? ?", Who(Known(Box("7&a"), Box("7&b")), Box("7&x"), Box("7&y")));

    [Fact]
    public void With_serial_numbers_the_ports_do_not_matter()
    {
        var known = Known(Box("7&a", "L"), Box("7&b", "R"));
        Assert.Equal("arduino-leonardo-2 arduino-leonardo", Who(known, Box("7&a", "R"), Box("7&b", "L")));
        Assert.Equal("arduino-leonardo-2", Who(known, Box("7&x", "R")));
        Assert.Equal("?", Who(Known(Box("7&a", "L")), Box("7&x", "R")));        // somebody else's box of the same kind
    }

    [Fact]
    public void Equal_serial_numbers_count_as_none() => Assert.Equal("arduino-leonardo-2 arduino-leonardo", Who(Known(Box("7&a", "123"), Box("7&b", "123")), Box("7&b", "123"), Box("7&a", "123")));

    [Fact]
    public void A_box_from_an_import_is_recognised_by_its_name_once_and_for_all()
    {
        var known = new List<InputDevice> { DeviceMatcher.NewEntry([], "arduino leonardo") };
        Assert.Equal("? arduino-leonardo", Who(known, Box("7&z", model: "Other"), Box("7&a")));
        Assert.Equal("? ?", Who(known, Box("7&a"), Box("7&b")));
        Assert.False(DeviceMatcher.Knows(known[0], Box("7&a")));
        DeviceMatcher.Learn(known[0], Box("7&a"));
        Assert.True(DeviceMatcher.Knows(known[0], Box("7&a")));
        Assert.Equal("arduino-leonardo ?", Who(known, Box("7&a"), Box("7&b")));
    }

    [Fact]
    public void Two_mixed_up_boxes_change_places_when_the_driver_shows_one_of_them()
    {
        var known = Known(Box("7&a"), Box("7&b"));
        DeviceMatcher.Assign(known, known[0], Box("7&b"));
        Assert.Equal("arduino-leonardo-2 arduino-leonardo", Who(known, Box("7&a"), Box("7&b")));
        DeviceMatcher.Assign(known, known[0], Box("7&new"));
        Assert.Equal("arduino-leonardo-2 arduino-leonardo", Who(known, Box("7&a"), Box("7&new")));
    }

    [Fact]
    public void Parts_of_one_wheel_base_are_different_devices()
    {
        FoundDevice Part(int number) => new($@"\\?\hid#vid_0eb7&pid_0020&col0{number}#8&c&0&000{number - 1}#{{4d1e55b2}}", 0x0EB7, 0x0020, "", "FANATEC Wheel");
        Assert.Equal(2, Part(2).Collection);
        Assert.Equal(0x20, Box("7&a").Collection);
        Assert.Equal("fanatec-wheel-2 fanatec-wheel", Who(Known(Part(1), Part(2)), Part(2), Part(1)));
        Assert.Equal("fanatec-wheel-2", Who(Known(Part(1), Part(2)), Part(2) with { Path = Part(2).Path.Replace("8&c", "9&d") }));
    }
}
