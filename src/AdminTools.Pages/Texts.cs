using System.Globalization;
using System.Windows.Markup;

namespace AdminTools.Pages;

/// <summary>Every visible word of the pages. Roda keeps its words in its own tables and passes no language to a Spoke, so this
/// Spoke has its own small table, English and Norwegian (Bokmål). A phrase with {0} is filled in by <see cref="Texts.Say"/>.</summary>
public enum Phrase
{
    // both pages
    Services, Events, Search, SearchServices, SearchEvents, Refresh, RefreshTip, Copy, CopyTip, Copied, CopyFailed, Selected, Stop, None,
    // services: columns, details, filter, status
    ColName, ColStartupType, ColStatus, Account, Program, ProcessId, Needs, NeededBy, PickService,
    StateRunning, StateStopped, StateStarting, StateStopping, StatePaused, StateContinuing, StatePausing,
    All, StartAutomatic, StartAutomaticDelayed, StartManual, StartDisabled, StartBoot, StartSystem,
    ReadingServices, ServicesAll, ServicesSome, NoServiceMatches, CouldNotReadServices,
    // events: filters, columns, details, status
    LogLabel, OpenFile, Level, LevelsTip, LevelCritical, LevelError, LevelWarning, LevelInformation, LevelVerbose,
    Time, AnyTime, LastHour, Last24Hours, Last7Days, Last30Days, ColSource, ColEventId, ColMessage, Computer,
    General, DetailsTab, PickEvent, ShowOlder, SaveAs,
    ReadingLog, ListingLogs, EventsAll, EventsNewest, NoEvents, NeedsRightsText, CouldNotReadLog, StoppedReading,
    Saving, EventsRead, SavedTo, SavedToEvtx, CouldNotSave, StoppedSaving, SaveFilter, OpenFilter, SaveTitle, OpenTitle,
}

public static class Texts
{
    /// <summary>"en" or "nb". Starts as the language of Windows' display (Norwegian for nb, nn and no); the window that holds the
    /// pages can set it.</summary>
    public static string Language { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "nb" or "nn" or "no" ? "nb" : "en";

    /// <summary>The phrase in the current language, with {0}, {1} filled from <paramref name="values"/>.</summary>
    public static string Say(Phrase phrase, params object[] values)
    {
        var (english, norwegian) = Table[phrase];
        string text = Language == "nb" ? norwegian : english;
        return values.Length == 0 ? text : string.Format(CultureInfo.CurrentCulture, text, values);
    }

    internal static readonly IReadOnlyDictionary<Phrase, (string En, string Nb)> Table = new Dictionary<Phrase, (string, string)>
    {
        [Phrase.Services] = ("Services", "Tjenester"),
        [Phrase.Events] = ("Events", "Hendelser"),
        [Phrase.Search] = ("Search", "Søk"),
        [Phrase.SearchServices] = ("Search services", "Søk i tjenester"),
        [Phrase.SearchEvents] = ("Search events", "Søk i hendelser"),
        [Phrase.Refresh] = ("Refresh", "Oppdater"),
        [Phrase.RefreshTip] = ("Read it again (F5)", "Les på nytt (F5)"),
        [Phrase.Copy] = ("Copy", "Kopier"),
        [Phrase.CopyTip] = ("Copy what is picked (Ctrl+C)", "Kopier det som er valgt (Ctrl+C)"),
        [Phrase.Copied] = ("Copied.", "Kopiert."),
        [Phrase.CopyFailed] = ("Windows would not let this program use the clipboard.", "Windows ville ikke la dette programmet bruke utklippstavlen."),
        [Phrase.Selected] = ("selected", "valgt"),
        [Phrase.Stop] = ("Stop", "Stopp"),
        [Phrase.None] = ("None", "Ingen"),

        [Phrase.ColName] = ("Name", "Navn"),
        [Phrase.ColStartupType] = ("Startup type", "Oppstartstype"),
        [Phrase.ColStatus] = ("Status", "Status"),
        [Phrase.Account] = ("Account", "Konto"),
        [Phrase.Program] = ("Program", "Program"),
        [Phrase.ProcessId] = ("Process ID", "Prosess-ID"),
        [Phrase.Needs] = ("Needs", "Trenger"),
        [Phrase.NeededBy] = ("Running services that need it", "Kjørende tjenester som trenger den"),
        [Phrase.PickService] = ("Pick a service to see its details.", "Velg en tjeneste for å se detaljene."),
        [Phrase.StateRunning] = ("Running", "Kjører"),
        [Phrase.StateStopped] = ("Stopped", "Stoppet"),
        [Phrase.StateStarting] = ("Starting", "Starter"),
        [Phrase.StateStopping] = ("Stopping", "Stopper"),
        [Phrase.StatePaused] = ("Paused", "På pause"),
        [Phrase.StateContinuing] = ("Continuing", "Fortsetter"),
        [Phrase.StatePausing] = ("Pausing", "Settes på pause"),
        [Phrase.All] = ("All", "Alle"),
        [Phrase.StartAutomatic] = ("Automatic", "Automatisk"),
        [Phrase.StartAutomaticDelayed] = ("Automatic (delayed start)", "Automatisk (utsatt start)"),
        [Phrase.StartManual] = ("Manual", "Manuell"),
        [Phrase.StartDisabled] = ("Disabled", "Deaktivert"),
        [Phrase.StartBoot] = ("Boot", "Oppstart"),
        [Phrase.StartSystem] = ("System", "System"),
        [Phrase.ReadingServices] = ("Reading the services", "Leser tjenestene"),
        [Phrase.ServicesAll] = ("{0} services, {1} running", "{0} tjenester, {1} kjører"),
        [Phrase.ServicesSome] = ("{0} of {1} services shown", "{0} av {1} tjenester vist"),
        [Phrase.NoServiceMatches] = ("No service matches.", "Ingen tjenester passer."),
        [Phrase.CouldNotReadServices] = ("Could not read the services: {0}", "Kunne ikke lese tjenestene: {0}"),

        [Phrase.LogLabel] = ("Log", "Logg"),
        [Phrase.OpenFile] = ("Open file...", "Åpne fil..."),
        [Phrase.Level] = ("Level", "Nivå"),
        [Phrase.LevelsTip] = ("With no level switched on, all levels are shown.", "Når ingen nivåer er slått på, vises alle nivåer."),
        [Phrase.LevelCritical] = ("Critical", "Kritisk"),
        [Phrase.LevelError] = ("Error", "Feil"),
        [Phrase.LevelWarning] = ("Warning", "Advarsel"),
        [Phrase.LevelInformation] = ("Information", "Informasjon"),
        [Phrase.LevelVerbose] = ("Verbose", "Detaljert"),
        [Phrase.Time] = ("Time", "Tidspunkt"),
        [Phrase.AnyTime] = ("Any time", "Når som helst"),
        [Phrase.LastHour] = ("Last hour", "Siste time"),
        [Phrase.Last24Hours] = ("Last 24 hours", "Siste 24 timer"),
        [Phrase.Last7Days] = ("Last 7 days", "Siste 7 dager"),
        [Phrase.Last30Days] = ("Last 30 days", "Siste 30 dager"),
        [Phrase.ColSource] = ("Source", "Kilde"),
        [Phrase.ColEventId] = ("Event ID", "Hendelses-ID"),
        [Phrase.ColMessage] = ("Message", "Melding"),
        [Phrase.Computer] = ("Computer", "Datamaskin"),
        [Phrase.General] = ("General", "Generelt"),
        [Phrase.DetailsTab] = ("Details", "Detaljer"),
        [Phrase.PickEvent] = ("Pick an event to see its details.", "Velg en hendelse for å se detaljene."),
        [Phrase.ShowOlder] = ("Show older events", "Vis eldre hendelser"),
        [Phrase.SaveAs] = ("Save as...", "Lagre som..."),
        [Phrase.ReadingLog] = ("Reading the {0} log", "Leser loggen {0}"),
        [Phrase.ListingLogs] = ("Listing the logs", "Finner loggene"),
        [Phrase.EventsAll] = ("{0} events", "{0} hendelser"),
        [Phrase.EventsNewest] = ("The {0} newest events are shown. Older ones are left.", "De {0} nyeste hendelsene vises. Eldre er igjen."),
        [Phrase.NoEvents] = ("No events match.", "Ingen hendelser passer."),
        [Phrase.NeedsRightsText] = ("The {0} log needs administrator rights, and Windows would not let this program read it.",
                                    "Loggen {0} krever administratorrettigheter, og Windows ville ikke la dette programmet lese den."),
        [Phrase.CouldNotReadLog] = ("Could not read the {0} log: {1}", "Kunne ikke lese loggen {0}: {1}"),
        [Phrase.StoppedReading] = ("Stopped. {0} events shown; \"Show older events\" goes on from there.",
                                   "Stoppet. {0} hendelser vises; «Vis eldre hendelser» fortsetter derfra."),
        [Phrase.StoppedSaving] = ("Stopped. Nothing was saved.", "Stoppet. Ingenting ble lagret."),
        [Phrase.Saving] = ("Saving the events", "Lagrer hendelsene"),
        [Phrase.EventsRead] = ("{0} events read", "{0} hendelser lest"),
        [Phrase.SavedTo] = ("Saved to {0}.", "Lagret i {0}."),
        [Phrase.SavedToEvtx] = ("Saved to {0}. The words in the search box are not applied to an .evtx file.",
                                "Lagret i {0}. Ordene i søkefeltet brukes ikke på en .evtx-fil."),
        [Phrase.CouldNotSave] = ("Could not save: {0}", "Kunne ikke lagre: {0}"),
        [Phrase.SaveFilter] = ("Windows event log (*.evtx)|*.evtx|Comma-separated values (*.csv)|*.csv|XML (*.xml)|*.xml",
                               "Windows-hendelseslogg (*.evtx)|*.evtx|Kommaseparerte verdier (*.csv)|*.csv|XML (*.xml)|*.xml"),
        [Phrase.OpenFilter] = ("Windows event log (*.evtx)|*.evtx", "Windows-hendelseslogg (*.evtx)|*.evtx"),
        [Phrase.SaveTitle] = ("Save the events", "Lagre hendelsene"),
        [Phrase.OpenTitle] = ("Open an event log file", "Åpne en hendelseslogg-fil"),
    };
}

/// <summary>A phrase in markup: <c>Text="{pages:Say Services}"</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class SayExtension : MarkupExtension
{
    public SayExtension(Phrase phrase) => Phrase = phrase;

    public Phrase Phrase { get; }

    public override object ProvideValue(IServiceProvider serviceProvider) => Texts.Say(Phrase);
}
