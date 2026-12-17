namespace Velkora.Workshop.Core.Rules;

/// <summary>
/// Postal addresses of the insurers the garages write to, taken from their own letters. Used to fill an insurer's
/// address when it is added. The garage can change any address in Settings.
/// </summary>
public static class KnownInsurers
{
    public static readonly IReadOnlyList<(string[] Keys, string Address)> List =
    [
        (["hnb"], "HNB General Insurance Ltd\n2nd Floor, Iceland Business Centre\nNo. 30, Sri Uttarananda Mawatha\nColombo 03"),
        (["ceylinco"], "Ceylinco General Insurance Ltd\nNo. 69, Janadhipathi Mawatha\nColombo 01"),
        (["continental"], "Continental Insurance Lanka Ltd\nNo. 79, C.W.W. Kannangara Mawatha\nColombo 07"),
        (["sri lanka insurance", "slic"], "Sri Lanka Insurance\nRakshana Mandiraya\nNo. 21, Vauxhall Street\nColombo 02"),
        (["sanasa"], "Sanasa General Insurance Company Ltd\nNo. 172, Elvitigala Mawatha\nColombo 08"),
        (["people"], "People's Insurance PLC\nNo. 07, Havelock Road\nColombo 05"),
        (["orient"], "Orient Insurance Ltd\nNo. 133, Bauddhaloka Mawatha\nColombo 04"),
        (["mbsl"], "MBSL Insurance\nNo. 519, T.B. Jayah Mawatha\nColombo 10"),
        (["lolc"], "LOLC General Insurance\nNo. 481, T.B. Jayah Mawatha\nColombo 10"),
        (["fairfirst"], "Fairfirst Insurance Ltd\nNo. 278/4, Access Towers 2\nUnion Place\nColombo 02"),
        (["co-op", "cooperative", "co-operative"], "Co-operative Insurance Co. Ltd\nCo-operative Insurance House\nNo. 74/5, Grandpass Road\nColombo 14"),
        (["allianz"], "Allianz Insurance Lanka Ltd\nNo. 675, Dr. Danister De Silva Mawatha\nColombo 09"),
    ];

    public static string AddressFor(string name)
    {
        var n = name.ToLowerInvariant();
        return List.FirstOrDefault(k => k.Keys.Any(n.Contains)).Address ?? "";
    }
}
