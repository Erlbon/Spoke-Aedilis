using System.Globalization;
using System.Windows.Markup;

namespace Aedilis.Pages;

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
    // changes that need rights (both pages): buttons, questions, results
    WaitingForWindows, Cancel, Close, WindowsError, TooManyServices, NameNotPassedOn, AnsweredNo, NothingToChange,
    Start, Restart, OpenWindowsServices, ServiceStarted, ServiceStopped, ServiceRestarted, StartupSet,
    StopOthersQuestion, RestartOthersQuestion, StopAll, RestartAll, StartupQuestion, SetManualAndStart,
    RefusedAccess, RefusedOthersNeedIt, RefusedNoAnswer, RefusedDisabled, RefusedGone, RefusedBusy, RefusedDependency, RefusedLogon,
    RefusedDependencyMissing, RefusedTimedOut, RefusedNoReason, RefusedOther, ChainNote, PowerShellNoReason,
    AskForRights, BackTo, CopyOfLog, CouldNotCopyLog, OpenWindowsEventViewer,
    // the window that holds the pages
    AppTitle, ToolsHeading, ToolsStrip, Tasks, Devices, Registry, OpensWindowsTool,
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
        [Phrase.NeedsRightsText] = ("The {0} log needs administrator rights. Windows asks you once. Then this page shows the last 7 days from a copy of the log. Refresh asks again.",
                                    "Loggen {0} krever administratorrettigheter. Windows spør deg én gang. Deretter viser siden de siste 7 dagene fra en kopi av loggen. Oppdater spør på nytt."),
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

        [Phrase.WaitingForWindows] = ("Waiting for Windows: its question first, then the change", "Venter på Windows: først spørsmålet, så endringen"),
        [Phrase.Cancel] = ("Cancel", "Avbryt"),
        [Phrase.Close] = ("Close", "Lukk"),
        [Phrase.WindowsError] = ("(Windows error {0})", "(Windows-feil {0})"),
        [Phrase.TooManyServices] = ("So many services need {0} that Windows cannot be asked about them all in one question. Use Windows' own Services for this.",
                                    "Så mange tjenester trenger {0} at Windows ikke kan spørres om alle i ett spørsmål. Bruk Windows' egen Tjenester til dette."),
        [Phrase.NameNotPassedOn] = ("The name of {0} holds a character that this program will not pass on to Windows' tool. Use Windows' own Services for this.",
                                    "Navnet på {0} har et tegn som dette programmet ikke gir videre til Windows' verktøy. Bruk Windows' egen Tjenester til dette."),
        [Phrase.AnsweredNo] = ("You answered No to Windows' question. Nothing was changed.", "Du svarte Nei på Windows' spørsmål. Ingenting ble endret."),
        [Phrase.NothingToChange] = ("{0} was already as asked. Nothing was changed.", "{0} var allerede som du ba om. Ingenting ble endret."),
        [Phrase.Start] = ("Start", "Start"),
        [Phrase.Restart] = ("Restart", "Start på nytt"),
        [Phrase.OpenWindowsServices] = ("Open Windows' Services", "Åpne Windows' Tjenester"),
        [Phrase.ServiceStarted] = ("{0} is running.", "{0} kjører."),
        [Phrase.ServiceStopped] = ("{0} is stopped.", "{0} er stoppet."),
        [Phrase.ServiceRestarted] = ("{0} was restarted.", "{0} ble startet på nytt."),
        [Phrase.StartupSet] = ("The startup type of {0} is now {1}.", "Oppstartstypen for {0} er nå {1}."),
        [Phrase.StopOthersQuestion] = ("Stopping {0} also stops the running services that need it: {1}. Stop all {2}?",
                                       "Når du stopper {0}, stoppes også de kjørende tjenestene som trenger den: {1}. Stoppe alle {2}?"),
        [Phrase.RestartOthersQuestion] = ("Restarting {0} also stops the running services that need it, and starts them again: {1}. Restart all {2}?",
                                          "Når du starter {0} på nytt, stoppes også de kjørende tjenestene som trenger den, og de startes igjen: {1}. Starte alle {2} på nytt?"),
        [Phrase.StopAll] = ("Stop all {0}", "Stopp alle {0}"),
        [Phrase.RestartAll] = ("Restart all {0}", "Start alle {0} på nytt"),
        [Phrase.StartupQuestion] = ("Startup type of {0}: now {1}. Windows asks once for the change.",
                                    "Oppstartstype for {0}: nå {1}. Windows spør én gang om endringen."),
        [Phrase.SetManualAndStart] = ("Set to Manual and start", "Sett til Manuell og start"),
        [Phrase.RefusedAccess] = ("Windows would not let this change {0}, even with administrator rights. Some services are protected by Windows itself.",
                                  "Windows ville ikke la denne endringen skje med {0}, selv med administratorrettigheter. Noen tjenester er beskyttet av Windows selv."),
        [Phrase.RefusedOthersNeedIt] = ("Windows would not stop {0}: other running services need it. Refresh the list and try again.",
                                        "Windows ville ikke stoppe {0}: andre tjenester som kjører trenger den. Oppdater listen og prøv igjen."),
        [Phrase.RefusedNoAnswer] = ("{0} did not answer Windows in time. It may still be starting or stopping: refresh the list.",
                                    "{0} svarte ikke Windows i tide. Den kan fortsatt holde på å starte eller stoppe: oppdater listen."),
        [Phrase.RefusedDisabled] = ("Windows would not start {0}. Its startup type is Disabled, so nothing can start it.",
                                    "Windows ville ikke starte {0}. Oppstartstypen er Deaktivert, så ingenting kan starte den."),
        [Phrase.RefusedGone] = ("{0} no longer exists. Refresh the list.", "{0} finnes ikke lenger. Oppdater listen."),
        [Phrase.RefusedBusy] = ("{0} is starting or stopping and takes no new request yet. Try again in a moment.",
                                "{0} starter eller stopper og tar ikke imot en ny forespørsel ennå. Prøv igjen om et øyeblikk."),
        [Phrase.RefusedDependency] = ("Windows could not start {0}: a service or group that it needs did not start.",
                                      "Windows kunne ikke starte {0}: en tjeneste eller gruppe den trenger, ble ikke startet."),
        [Phrase.RefusedLogon] = ("Windows could not start {0}: the account it runs as was refused. The account is changed in Windows' own Services.",
                                 "Windows kunne ikke starte {0}: kontoen den kjører som, ble avvist. Kontoen endres i Windows' egen Tjenester."),
        [Phrase.RefusedDependencyMissing] = ("Windows could not start {0}: a service that it needs is missing or has been deleted.",
                                             "Windows kunne ikke starte {0}: en tjeneste den trenger, mangler eller er slettet."),
        [Phrase.RefusedTimedOut] = ("{0} did not reach the wanted state within 30 seconds. It may still be on its way: refresh the list.",
                                    "{0} nådde ikke ønsket tilstand innen 30 sekunder. Den kan fortsatt være på vei: oppdater listen."),
        [Phrase.RefusedNoReason] = ("Windows' PowerShell stopped without saying why, so nothing more is known. Refresh the list to see what changed, or use Windows' own Services.",
                                    "Windows' PowerShell stoppet uten å si hvorfor, så mer er ikke kjent. Oppdater listen for å se hva som ble endret, eller bruk Windows' egen Tjenester."),
        [Phrase.RefusedOther] = ("Windows would not do it with {0}: {1}", "Windows ville ikke gjøre det med {0}: {1}"),
        [Phrase.ChainNote] = ("The change covered {0} and the services that need it, one after the other. Windows may have stopped at one of the others, and some of them may not be running now: refresh the list to see which.",
                              "Endringen gjaldt {0} og tjenestene som trenger den, én etter én. Windows kan ha stoppet ved en av de andre, og noen av dem kjører kanskje ikke nå: oppdater listen for å se hvilke."),
        [Phrase.PowerShellNoReason] = ("Windows' PowerShell stopped without saying why.", "Windows' PowerShell stoppet uten å si hvorfor."),
        [Phrase.AskForRights] = ("Ask Windows for rights", "Be Windows om rettigheter"),
        [Phrase.BackTo] = ("Back to {0}", "Tilbake til {0}"),
        [Phrase.CopyOfLog] = ("The last 7 days of the {0} log, from a copy made at {1}. Refresh asks Windows again.",
                              "De siste 7 dagene av loggen {0}, fra en kopi laget {1}. Oppdater spør Windows på nytt."),
        [Phrase.CouldNotCopyLog] = ("Windows would not copy the {0} log: {1}", "Windows ville ikke kopiere loggen {0}: {1}"),
        [Phrase.OpenWindowsEventViewer] = ("Open Windows' Event Viewer", "Åpne Windows' Hendelsesvisning"),

        [Phrase.AppTitle] = ("Administration tools", "Administrasjonsverktøy"),
        [Phrase.ToolsHeading] = ("Tools", "Verktøy"),
        [Phrase.ToolsStrip] = ("The tools", "Verktøyene"),
        [Phrase.Tasks] = ("Tasks", "Oppgaver"),
        [Phrase.Devices] = ("Devices", "Enheter"),
        [Phrase.Registry] = ("Registry", "Registeret"),
        [Phrase.OpensWindowsTool] = ("↗ opens Windows' own tool until its page is built", "↗ åpner Windows' eget verktøy til siden er bygget"),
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
