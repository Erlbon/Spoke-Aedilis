using System.Globalization;
using Aedilis.Engine.Devices;

namespace Aedilis.Pages;

/// <summary>A device's state and driver in words, in the page's language. Windows gives a number for a device that does not work
/// and no text for it: the texts are Device Manager's own, in English and Norwegian.</summary>
internal static class DeviceWords
{
    private static readonly IReadOnlyDictionary<int, (string En, string Nb)> Problems = new Dictionary<int, (string, string)>
    {
        [1] = ("The device is not set up correctly.", "Enheten er ikke satt opp riktig."),
        [3] = ("The driver may be damaged, or Windows is short of memory.", "Driveren kan være skadet, eller Windows har lite minne."),
        [10] = ("The device cannot start.", "Enheten kan ikke starte."),
        [12] = ("The device cannot find enough free resources to use.", "Enheten finner ikke nok ledige ressurser."),
        [14] = ("The device cannot work until the PC is restarted.", "Enheten kan ikke virke før PC-en startes på nytt."),
        [18] = ("The drivers for the device must be installed again.", "Driverne for enheten må installeres på nytt."),
        [19] = ("Windows cannot start the device: its settings in the registry are incomplete or damaged.", "Windows kan ikke starte enheten: innstillingene i registeret er ufullstendige eller skadet."),
        [21] = ("Windows is removing the device.", "Windows fjerner enheten."),
        [22] = ("The device is switched off.", "Enheten er slått av."),
        [24] = ("The device is not there or does not work properly.", "Enheten er ikke til stede eller virker ikke som den skal."),
        [28] = ("The drivers for the device are not installed.", "Driverne for enheten er ikke installert."),
        [31] = ("The device does not work properly: Windows cannot load the drivers it needs.", "Enheten virker ikke som den skal: Windows kan ikke laste driverne den trenger."),
        [32] = ("A driver for the device is switched off.", "En driver for enheten er slått av."),
        [33] = ("Windows cannot tell which resources the device needs.", "Windows kan ikke avgjøre hvilke ressurser enheten trenger."),
        [34] = ("Windows cannot work out the device's settings: they must be set by hand.", "Windows kan ikke avgjøre innstillingene til enheten: de må settes for hånd."),
        [35] = ("The PC's firmware gives too little information to set up the device.", "PC-ens fastvare gir for lite informasjon til å sette opp enheten."),
        [36] = ("The device asks for an interrupt that is already taken.", "Enheten ber om et avbrudd som allerede er opptatt."),
        [37] = ("Windows cannot start the driver for the device: the driver reported a failure.", "Windows kan ikke starte driveren for enheten: driveren meldte feil."),
        [38] = ("Windows cannot load the driver: an earlier copy is still in memory.", "Windows kan ikke laste driveren: en tidligere kopi ligger fortsatt i minnet."),
        [39] = ("Windows cannot load the driver: it is damaged or missing.", "Windows kan ikke laste driveren: den er skadet eller mangler."),
        [40] = ("Windows cannot read the device's service key in the registry: it is missing or damaged.", "Windows kan ikke lese tjenestenøkkelen til enheten i registeret: den mangler eller er skadet."),
        [41] = ("Windows loaded the driver, but cannot find the device.", "Windows lastet driveren, men finner ikke enheten."),
        [42] = ("Another device with the same address is already there.", "En annen enhet med samme adresse finnes allerede."),
        [43] = ("Windows stopped the device because it reported problems.", "Windows stoppet enheten fordi den meldte problemer."),
        [44] = ("A program or service stopped the device.", "Et program eller en tjeneste stoppet enheten."),
        [45] = ("The device is not connected now.", "Enheten er ikke tilkoblet nå."),
        [47] = ("The device is ready to be removed safely.", "Enheten er klar til å fjernes trygt."),
        [48] = ("Windows blocked the software for the device because of known problems with it.", "Windows har blokkert programvaren for enheten på grunn av kjente problemer."),
        [49] = ("Windows cannot start new devices: the registry is too big.", "Windows kan ikke starte nye enheter: registeret er for stort."),
        [50] = ("Windows cannot apply all the device's properties.", "Windows kan ikke bruke alle egenskapene til enheten."),
        [51] = ("The device is waiting for another device to start.", "Enheten venter på at en annen enhet skal starte."),
        [52] = ("Windows cannot check the digital signature of the drivers for the device.", "Windows kan ikke kontrollere den digitale signaturen til driverne for enheten."),
        [53] = ("The device is reserved for use by the debugger.", "Enheten er reservert for bruk av feilsøkeren."),
        [54] = ("The device failed and is being reset.", "Enheten feilet og blir tilbakestilt."),
    };

    /// <summary>"Working", "Disabled", "Not connected", or the problem in words.</summary>
    public static string Status(DeviceEntry device) =>
        !device.Present ? Texts.Say(Phrase.DeviceNotConnected)
        : device.Disabled ? Texts.Say(Phrase.DeviceDisabled)
        : device.Problem == 0 ? Texts.Say(Phrase.DeviceWorking)
        : Texts.Say(Phrase.DeviceProblem, device.Problem);

    /// <summary>What Windows says about the problem, with its number.</summary>
    public static string Problem(int code) =>
        Problems.TryGetValue(code, out var words) ? Texts.Say(Phrase.ProblemCode, code, Texts.Language == "nb" ? words.Nb : words.En)
                                                  : Texts.Say(Phrase.ProblemUnknown, code);

    public static string Driver(DeviceEntry device)
    {
        var parts = new[] { device.DriverVersion, device.DriverDate?.ToString("d", CultureInfo.CurrentCulture) ?? "", device.DriverProvider }.Where(p => p.Length > 0);
        return string.Join(", ", parts);
    }
}
