namespace Liaison.Mediator.Benchmarks.R1.Prototypes;

/// <summary>
/// Stand-ins for the other message types of an application with about 64 of them.
/// </summary>
/// <remarks>
/// A frozen dictionary with four keys or fewer searches them one by one. With these keys added, the
/// type lookups in the prototypes hash, as they would in an application of that size, so their cost
/// does not depend on how few message types this project declares. Nothing sends these types.
/// </remarks>
internal static class LookupFiller
{
    public static readonly Type[] Types =
    [
        typeof(Message00), typeof(Message01), typeof(Message02), typeof(Message03),
        typeof(Message04), typeof(Message05), typeof(Message06), typeof(Message07),
        typeof(Message08), typeof(Message09), typeof(Message10), typeof(Message11),
        typeof(Message12), typeof(Message13), typeof(Message14), typeof(Message15),
        typeof(Message16), typeof(Message17), typeof(Message18), typeof(Message19),
        typeof(Message20), typeof(Message21), typeof(Message22), typeof(Message23),
        typeof(Message24), typeof(Message25), typeof(Message26), typeof(Message27),
        typeof(Message28), typeof(Message29), typeof(Message30), typeof(Message31),
        typeof(Message32), typeof(Message33), typeof(Message34), typeof(Message35),
        typeof(Message36), typeof(Message37), typeof(Message38), typeof(Message39),
        typeof(Message40), typeof(Message41), typeof(Message42), typeof(Message43),
        typeof(Message44), typeof(Message45), typeof(Message46), typeof(Message47),
        typeof(Message48), typeof(Message49), typeof(Message50), typeof(Message51),
        typeof(Message52), typeof(Message53), typeof(Message54), typeof(Message55),
        typeof(Message56), typeof(Message57), typeof(Message58), typeof(Message59),
        typeof(Message60), typeof(Message61),
    ];

    private sealed class Message00;
    private sealed class Message01;
    private sealed class Message02;
    private sealed class Message03;
    private sealed class Message04;
    private sealed class Message05;
    private sealed class Message06;
    private sealed class Message07;
    private sealed class Message08;
    private sealed class Message09;
    private sealed class Message10;
    private sealed class Message11;
    private sealed class Message12;
    private sealed class Message13;
    private sealed class Message14;
    private sealed class Message15;
    private sealed class Message16;
    private sealed class Message17;
    private sealed class Message18;
    private sealed class Message19;
    private sealed class Message20;
    private sealed class Message21;
    private sealed class Message22;
    private sealed class Message23;
    private sealed class Message24;
    private sealed class Message25;
    private sealed class Message26;
    private sealed class Message27;
    private sealed class Message28;
    private sealed class Message29;
    private sealed class Message30;
    private sealed class Message31;
    private sealed class Message32;
    private sealed class Message33;
    private sealed class Message34;
    private sealed class Message35;
    private sealed class Message36;
    private sealed class Message37;
    private sealed class Message38;
    private sealed class Message39;
    private sealed class Message40;
    private sealed class Message41;
    private sealed class Message42;
    private sealed class Message43;
    private sealed class Message44;
    private sealed class Message45;
    private sealed class Message46;
    private sealed class Message47;
    private sealed class Message48;
    private sealed class Message49;
    private sealed class Message50;
    private sealed class Message51;
    private sealed class Message52;
    private sealed class Message53;
    private sealed class Message54;
    private sealed class Message55;
    private sealed class Message56;
    private sealed class Message57;
    private sealed class Message58;
    private sealed class Message59;
    private sealed class Message60;
    private sealed class Message61;
}
