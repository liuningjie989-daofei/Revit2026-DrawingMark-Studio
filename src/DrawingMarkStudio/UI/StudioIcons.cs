using System.Windows.Media;

namespace DrawingMarkStudio.UI;

internal static class StudioIcons
{
    private static readonly Dictionary<string, Geometry> Art = new(StringComparer.Ordinal)
    {
        ["plus"] = Draw("M4,10H16 M10,4V16"),
        ["minus"] = Draw("M4,10H16"),
        ["up"] = Draw("M4,13L10,7 16,13"),
        ["down"] = Draw("M4,7L10,13 16,7"),
        ["question"] = Draw("M10,1.5A8.5,8.5 0 1 0 10,18.5A8.5,8.5 0 1 0 10,1.5 M7.6,7.5A2.5,2.5 0 1 1 11,9.8Q10,10.2 10,11.7 M10,14.3V14.6"),
        ["settings"] = Draw("M3,5H7 M11,5H17 M3,15H11 M15,15H17 M9,3A2,2 0 1 0 9,7A2,2 0 1 0 9,3 M13,13A2,2 0 1 0 13,17A2,2 0 1 0 13,13"),
        ["studio"] = Draw("M2,3H18V17H2Z M2,7H18 M8,7V17 M4,10H6 M4,13H6"),
        ["parameters"] = Draw("M3,3H10V10H3Z M3,14H9 M3,17H8 M14,9V17 M10,13H18"),
        ["edit"] = Draw("M3,4H11 M3,9H8 M3,14H6 M9,16L10,12 16,6 19,9 13,15Z M14,8L17,11"),
        ["family"] = Draw("M2,6L8,3 14,6 8,9Z M2,6V13L8,16V9 M11,17L12,14 17,9 19,11 14,16Z"),
        ["rename"] = Draw("M3,2H12L16,6V9 M3,2V17H8 M6,7H11 M6,10H9 M10,17L11,14 17,8 19,10 13,16Z"),
        ["sync"] = Draw("M3,8A7,7 0 0 1 16,6L17,8 M17,4V8H13 M17,12A7,7 0 0 1 4,14L3,12 M3,16V12H7"),
        ["void"] = Draw("M2,2H14V7H8V14H2Z M8,8H18V18H8Z M9,12L12,9 M9,16L16,9 M13,17L17,13"),
        ["hole"] = Draw("M2,3H6V8H2Z M2,12H6V17H2Z M14,3H18V8H14Z M14,12H18V17H14Z M4,10H16 M11,7L14,10 11,13"),
        ["cloud"] = Draw("M6,16H5A4,4 0 0 1 5,8A6,6 0 0 1 16,8A4,4 0 0 1 15,16H14 M10,9V18 M7,15L10,18 13,15"),
        ["points"] = Draw("M2,17L8,11 M5,7A6,6 0 1 0 17,7A6,6 0 1 0 5,7 M10,5L12,4V10 M10,10H14"),
        ["survey"] = Draw("M2,3V17H17 M5,14L13,6 M8,6H13V11 M6,3H8 M17,12V14"),
        ["leader"] = Draw("M2,16H7L13,6H18 M2,13V18 M11,16H18 M15,13L18,16 15,19"),
        ["spot"] = Draw("M10,1V6 M10,14V19 M1,10H6 M14,10H19 M4,10A6,6 0 1 0 16,10A6,6 0 1 0 4,10 M9,10H11"),
        ["level"] = Draw("M1,13H19 M3,6L9,13 15,6Z M13,16H18 M4,16H9"),
        ["dim"] = Draw("M2,3V17 M18,3V17 M2,10H18 M6,6L2,10 6,14 M14,6L18,10 14,14"),
        ["align"] = Draw("M2,2V18 M6,3H18V8H6Z M6,12H14V17H6Z"),
        ["link"] = Draw("M2,2L18,18 M4,6Q2,8 1,10Q6,17 13,15 M7,5Q14,3 19,10L16,13 M8,8A3,3 0 0 0 12,12"),
        ["clash"] = Draw("M2,3H11V12H2Z M9,8H18V17H9Z M4,16L16,4"),
        ["midp"] = Draw("M3,2H14L17,5V10 M3,2V18H9 M6,6H12 M6,10H9 M14,11V19 M10,15H18"),
        ["publish"] = Draw("M3,11V17H17V11 M10,2V13 M6,6L10,2 14,6"),
        ["qa"] = Draw("M10,2L17,5V10Q16,15 10,18Q4,15 3,10V5Z M6,10L9,13 14,7"),
        ["verify"] = Draw("M2,3H15V8 M2,3V16H8 M2,7H15 M7,7V16 M10,13A4,4 0 1 0 18,13A4,4 0 1 0 10,13 M13,13L14,14 16,12"),
        ["id"] = Draw("M3,7V3H7 M13,3H17V7 M3,13V17H7 M13,17H17V13 M7,10A3,3 0 1 0 13,10A3,3 0 1 0 7,10"),
        ["open"] = Draw("M2,16V4H8L10,6H17V9 M2,16L5,9H19L16,16Z"),
        ["sheet"] = Draw("M4,2H12L16,6V18H4Z M12,2V6H16 M7,10H13 M7,14H11"),
        ["preview"] = Draw("M1,10Q10,-2 19,10Q10,22 1,10Z M7,10A3,3 0 1 0 13,10A3,3 0 1 0 7,10"),
        ["copy"] = Draw("M7,7H17V18H7Z M4,14H3V3H13V4"),
        ["pick"] = Draw("M3,2L17,10 11,11 9,17Z M11,11L17,17"),
        ["undo"] = Draw("M8,4L3,9 8,14 M3,9H12Q17,9 17,15V16"),
        ["clear"] = Draw("M3,3L17,17 M17,3L3,17"),
        ["check"] = Draw("M2,10L8,16 18,4"),
        ["all"] = Draw("M2,9L7,14 15,5 M10,13L12,15 19,7"),
        ["right"] = Draw("M3,10H17 M11,4L17,10 11,16"),
        ["left"] = Draw("M17,10H3 M9,4L3,10 9,16"),
        ["play"] = Draw("M5,2L18,10 5,18Z"),
        ["stop"] = Draw("M4,4H16V16H4Z"),
        ["list"] = Draw("M2,4H4 M8,4H18 M2,10H4 M8,10H18 M2,16H4 M8,16H18"),
        ["csv"] = Draw("M2,3H17V10 M2,3V17H10 M2,8H17 M7,8V17 M14,11V18 M11,15L14,18 17,15"),
        ["import"] = Draw("M3,12V17H17V12 M10,2V13 M6,9L10,13 14,9"),
        ["cut3d"] = Draw("M2,6L10,2 18,6 10,10Z M2,6V14L10,18 18,14V6 M10,10V18 M2,10L10,14 18,10"),
        ["trash"] = Draw("M2,5H18 M7,5V2H13V5 M4,5L5,18H15L16,5 M8,8V15 M12,8V15"),
        ["new"] = Draw("M2,10H18 M10,2V18"),
        ["save"] = Draw("M3,3H14L17,6V17H3Z M7,3V8H13V3 M7,17V12H13V17"),
        ["external"] = Draw("M8,4H3V17H16V12 M10,10L18,2 M11,2H18V9"),
        ["search"] = Draw("M2,8A6,6 0 1 0 14,8A6,6 0 1 0 2,8 M12,12L18,18"),
        ["ai"] = Draw("M9,2Q9,10 1,10Q9,10 9,18Q9,10 17,10Q9,10 9,2 M16,1V6 M13.5,3.5H18.5"),
        ["read"] = Draw("M2,3H18V17H2Z M5,6L15,14 M15,6L5,14"),
        ["show"] = Draw("M3,5H17 M3,10H13 M3,15H10 M14,14L16,16 19,12"),
        ["hide"] = Draw("M2,2L18,18 M4,6L1,10Q6,17 13,15 M7,5Q14,3 19,10L16,13"),
        ["log"] = Draw("M4,2H16V18H4Z M7,6H13 M7,10H13 M7,14H11"),
    };

    private static Geometry Draw(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

    public static Geometry Get(string name) => Art[name];
}
