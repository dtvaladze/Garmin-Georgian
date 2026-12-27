namespace GarminGeorgian.Core;

// Everything the user can read. Core decides which one, Texts has the words.
public enum TextId
{
    // The window
    Watch, WatchLine, NotRead, Backup, BackupLine, BackupIncompleteLine, NoBackup,
    TitleFont, TextFont, SenderFont,
    Original, Georgian, Unknown, WaitingForRestart, IncompleteCopy, OtherFileWaiting,
    ReadWatch, BackUp, WriteGeorgian, Restore, RemoveWaiting, OpenFolder, Details, Copy, About, Cancel, Close,
    ExplainRead, ExplainBackUp, ExplainWrite, ExplainRestore, ExplainRemove,
    // Status
    Welcome, Ready, Finished, BackupDone, BackupIncomplete, Removed,
    Reading, BackingUp, Copying, Removing, Checking,
    RestartNow, RestartThenAgain,
    // After something went wrong
    NotAllCopied, NotRemoved, SafeToUnplug, RemoveThenLook, ReconnectAndRead, KeepChargingAndAsk,
    NoWatch, SeveralWatches, WatchBusy, Disconnected, CannotReadWatch, DiskProblem, CannotLog, ReadAgain, UnexpectedError,
    // Why a button is off
    ReadFirst, NoFonts, OtherModel, RemoveFirst, RestartFirst, RestartToLoad, UnknownFont, AllGeorgian, AllOriginal, BackUpFirst,
    NoSpace, NothingToRemove, Protected,
    // Confirmation
    ConfirmWrite, ConfirmRestore, ConfirmRemove, ConfirmFonts, TickSynced, TickBattery, TickExpress, TickUpdates, ExpressRunning,
    OtherSoftware, TickOtherSoftware, StayConnected,
    // Closing and About
    CannotClose, NotAnswering, AboutPurpose, AboutUnofficial, AboutPrivacy, AboutProject, AboutLicences
}
