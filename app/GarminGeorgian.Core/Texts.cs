using System.Globalization;

namespace GarminGeorgian.Core;

public static class Texts
{
    private static readonly CultureInfo Ka = CultureInfo.GetCultureInfo("ka-GE"), En = CultureInfo.GetCultureInfo("en-GB");

    public static Language Default(CultureInfo ui) => ui.TwoLetterISOLanguageName == "ka" ? Language.Georgian : Language.English;

    public static string Get(Language language, TextId id, params object[] values) =>
        string.Format(language == Language.Georgian ? Ka : En,Raw(language,id),values);

    public static string Get(Language language, Message message)
    {
        string text = Get(language,message.Id,message.Values.Select(v => v is TextId id ? Get(language,id) : v).ToArray());
        return message.First is { } first ? Get(language,first) + " " + text : text;
    }

    internal static string Raw(Language language, TextId id) => language == Language.Georgian ? All[id].Ka : All[id].En;

    private static readonly Dictionary<TextId,(string Ka,string En)> All = new()
    {
        [TextId.Watch] = ("საათი","Watch"),
        [TextId.WatchLine] = ("{0}, პროგრამის ვერსია {1}","{0}, software {1}"),
        [TextId.NotRead] = ("ჯერ არ წაკითხულა","Not read yet"),
        [TextId.Backup] = ("სარეზერვო ასლი","Backup"),
        [TextId.BackupLine] = ("{0} შრიფტი, {1:d MMM yyyy}, შემოწმებულია","{0} fonts, {1:d MMM yyyy}, checked"),
        [TextId.BackupIncompleteLine] = ("{0} შრიფტი, {1:d MMM yyyy}, არასრული","{0} fonts, {1:d MMM yyyy}, incomplete"),
        [TextId.NoBackup] = ("ჯერ არ არის","None yet"),
        [TextId.TitleFont] = ("სათაურის ხაზი","Title line"),
        [TextId.TextFont] = ("შეტყობინების ტექსტი","Message text"),
        [TextId.SenderFont] = ("გამგზავნის სახელი","Sender's name"),
        [TextId.Original] = ("Garmin-ის ორიგინალი","Garmin original"),
        [TextId.Georgian] = ("ქართული","Georgian"),
        [TextId.Unknown] = ("უცნობი შრიფტი","Unknown font"),
        [TextId.WaitingForRestart] = ("ჩაწერილია, ელოდება გადატვირთვას","Copied, waiting for the restart"),
        [TextId.IncompleteCopy] = ("არასრული ასლი","Incomplete copy"),
        [TextId.OtherFileWaiting] = ("სხვა ფაილი ელოდება გადატვირთვას","Another file is waiting"),
        [TextId.ReadWatch] = ("საათის წაკითხვა","Read watch"),
        [TextId.BackUp] = ("ასლის შენახვა","Back up"),
        [TextId.WriteGeorgian] = ("ქართულის ჩაწერა","Write Georgian"),
        [TextId.Restore] = ("ორიგინალის დაბრუნება","Restore"),
        [TextId.RemoveWaiting] = ("მომლოდინე ასლის წაშლა","Remove waiting copy"),
        [TextId.OpenFolder] = ("საქაღალდის გახსნა","Open backup folder"),
        [TextId.Details] = ("დეტალები","Details"),
        [TextId.Copy] = ("კოპირება","Copy"),
        [TextId.About] = ("შესახებ","About"),
        [TextId.Cancel] = ("გაუქმება","Cancel"),
        [TextId.Close] = ("დახურვა","Close"),

        [TextId.ExplainRead] = ("გვიჩვენებს, რა შრიფტებია საათზე. არაფერს ცვლის.","Shows which fonts are on the watch. Changes nothing."),
        [TextId.ExplainBackUp] = ("ინახავს საათის ყველა შრიფტს ამ კომპიუტერში. საათზე არაფერს ცვლის.","Saves all fonts of the watch on this PC. Changes nothing on the watch."),
        [TextId.ExplainWrite] = ("წერს ქართულ შრიფტებს. საჭიროა საათის გადატვირთვა.","Copies the Georgian fonts. Needs a restart of the watch."),
        [TextId.ExplainRestore] = ("აბრუნებს Garmin-ის ორიგინალ შრიფტებს. საჭიროა საათის გადატვირთვა.","Puts Garmin's original fonts back. Needs a restart of the watch."),
        [TextId.ExplainRemove] = ("შლის ასლს, რომელიც საათს ჯერ არ ჩაუტვირთავს.","Removes a copy that the watch has not loaded yet."),

        [TextId.Welcome] = ("შეაერთეთ საათი კაბელით და დააჭირეთ „საათის წაკითხვას“.","Connect the watch with its cable and press Read watch."),
        [TextId.Ready] = ("მზად არის. ჩასაწერი შრიფტები: {0}.","Ready. Fonts that can be written: {0}."),
        [TextId.Finished] = ("დასრულებულია. სამივე შრიფტი ქართულია.","Finished. All three fonts are Georgian."),
        [TextId.BackupDone] = ("ასლი შენახული და შემოწმებულია. რჩევა: გადაიტანეთ საქაღალდის ასლი მეორე დისკზეც.",
            "The backup is saved and checked. Tip: copy its folder to a second drive too."),
        [TextId.BackupIncomplete] = ("ასლი არასრულია: საათმა ყველა შრიფტი არ გადმოსცა. სცადეთ თავიდან.",
            "The backup is incomplete: the watch did not hand over every font. Try again."),
        [TextId.Removed] = ("მომლოდინე ასლი წაშლილია. საათის გამოერთება უსაფრთხოა.","The waiting copy is gone. It is safe to unplug the watch."),
        [TextId.Reading] = ("მიმდინარეობს საათის წაკითხვა. არ გამოაერთოთ.","Reading the watch. Do not unplug it."),
        [TextId.BackingUp] = ("შრიფტები ინახება ამ კომპიუტერში. არ გამოაერთოთ საათი.","Saving the fonts on this PC. Do not unplug the watch."),
        [TextId.Copying] = ("იწერება: {0} ({1}/{2}). არ გამოაერთოთ საათი.","Copying: {0} ({1} of {2}). Do not unplug the watch."),
        [TextId.Removing] = ("მომლოდინე ასლი იშლება. არ გამოაერთოთ საათი.","Removing the waiting copy. Do not unplug the watch."),
        [TextId.Checking] = ("მიმდინარეობს შემოწმება. არ გამოაერთოთ საათი.","Checking. Do not unplug the watch."),
        [TextId.RestartNow] = ("მზად არის. გამოაერთეთ საათი და გადატვირთეთ: გეჭიროთ CTRL, სანამ გამოირთვება, შემდეგ ისევ დააჭირეთ და გეჭიროთ CTRL.",
            "Done. Unplug the watch and restart it: hold CTRL until it turns off, then hold CTRL again."),
        [TextId.RestartThenAgain] = ("ეს ეტაპი დასრულდა. გამოაერთეთ და გადატვირთეთ საათი (გეჭიროთ CTRL, სანამ გამოირთვება, შემდეგ ისევ CTRL). მერე შეაერთეთ და დააჭირეთ „საათის წაკითხვას“. დარჩენილია: {0}.",
            "This round is done. Unplug and restart the watch (hold CTRL until it turns off, then CTRL again). Then reconnect it and press Read watch. Still to do: {0}."),

        [TextId.NotAllCopied] = ("ჩაწერა ბოლომდე ვერ დასრულდა.","The copy did not finish."),
        [TextId.NotRemoved] = ("წაშლა ვერ მოხერხდა.","Removing it failed."),
        [TextId.SafeToUnplug] = ("საათის გამოერთება უსაფრთხოა.","It is safe to unplug the watch."),
        [TextId.RemoveThenLook] = ("არ გადატვირთოთ საათი. მასზე არასრული ასლია. დააჭირეთ „მომლოდინე ასლის წაშლას“.",
            "Do not restart the watch. An incomplete copy is on it. Press Remove waiting copy."),
        [TextId.ReconnectAndRead] = ("არ გადატვირთოთ საათი. ხელახლა შეაერთეთ და დააჭირეთ „საათის წაკითხვას“.",
            "Do not restart the watch. Reconnect it and press Read watch."),
        [TextId.KeepChargingAndAsk] = ("არ გადატვირთოთ საათი. დატოვეთ დამტენზე და გაუგზავნეთ დეტალები მას, ვინც ეს პროგრამა მოგცათ, ან დაწერეთ პროექტის გვერდზე (იხ. „შესახებ“).",
            "Do not restart the watch. Leave it on the charger and send the details to the person who gave you this app, or report them on the project page (see About)."),
        [TextId.NoWatch] = ("საათი ვერ მოიძებნა. შეაერთეთ კაბელით და სცადეთ თავიდან.","No watch found. Connect it with its cable and try again."),
        [TextId.SeveralWatches] = ("შეერთებულია რამდენიმე Garmin-ის მოწყობილობა. დატოვეთ მხოლოდ ერთი.","Several Garmin devices are connected. Leave only one."),
        [TextId.WatchBusy] = ("დახურეთ Garmin Express და Explorer, გამოაერთეთ საათი, შეაერთეთ და სცადეთ თავიდან.",
            "Close Garmin Express and Explorer, unplug, reconnect, try again."),
        [TextId.Disconnected] = ("საათთან კავშირი გაწყდა. შეაერთეთ და სცადეთ თავიდან.","The connection to the watch was lost. Reconnect it and try again."),
        [TextId.CannotReadWatch] = ("საათის სრულად წაკითხვა ვერ მოხერხდა. გამოაერთეთ, შეაერთეთ და სცადეთ თავიდან.",
            "The watch could not be read completely. Unplug it, reconnect it and try again."),
        [TextId.DiskProblem] = ("ამ კომპიუტერში შენახვა ვერ მოხერხდა. შეამოწმეთ, არის თუ არა დისკზე თავისუფალი ადგილი.",
            "Saving on this PC failed. Check that the drive has free space."),
        [TextId.CannotLog] = ("ჟურნალში ჩაწერა ვერ მოხერხდა, ამიტომ საათზე არაფერი გაგზავნილა.","The log could not be written, so nothing was sent to the watch."),
        [TextId.ReadAgain] = ("საათი შეიცვალა ან გამოერთდა. არაფერი გაგზავნილა. დააჭირეთ „საათის წაკითხვას“.",
            "The watch changed or was unplugged. Nothing was sent. Press Read watch."),
        [TextId.UnexpectedError] = ("მოხდა მოულოდნელი შეცდომა. საათზე არაფერი გაგზავნილა.","Something unexpected happened. Nothing was sent to the watch."),

        [TextId.ReadFirst] = ("ჯერ წაიკითხეთ საათი.","Read the watch first."),
        [TextId.NoFonts] = ("ამ საათზე შრიფტები ვერ მოიძებნა.","No fonts were found on this watch."),
        [TextId.OtherModel] = ("ეს სხვა მოდელია. შესაძლებელია მხოლოდ ასლის შენახვა.","This is another model. Only a backup is possible."),
        [TextId.RemoveFirst] = ("ჯერ წაშალეთ არასრული ასლი.","Remove the incomplete copy first."),
        [TextId.RestartFirst] = ("საათზე სხვა ფაილები ელოდება, მაგალითად Garmin-ის განახლება. გადატვირთეთ საათი და წაიკითხეთ თავიდან.",
            "Other files are waiting on the watch, for example a Garmin update. Restart the watch and read it again."),
        [TextId.RestartToLoad] = ("ასლი ელოდება გადატვირთვას. გადატვირთეთ საათი და წაიკითხეთ თავიდან. თუ ისევ ელოდება, შეგიძლიათ წაშალოთ.",
            "A copy is waiting for the restart. Restart the watch and read it again. If it is still waiting then, you can remove it."),
        [TextId.UnknownFont] = ("Garmin-მა შრიფტი შეცვალა. საჭიროა ამ პროგრამის ახალი ვერსია.","Garmin changed a font. This app needs a new version."),
        [TextId.AllGeorgian] = ("სამივე შრიფტი უკვე ქართულია.","All three fonts are already Georgian."),
        [TextId.AllOriginal] = ("სამივე შრიფტი უკვე ორიგინალია.","All three fonts are already Garmin's originals."),
        [TextId.BackUpFirst] = ("ჯერ შეინახეთ ასლი.","Make a backup first."),
        [TextId.NoSpace] = ("საათზე საკმარისი თავისუფალი ადგილი არ არის.","The watch does not have enough free space."),
        [TextId.NothingToRemove] = ("წასაშლელი არაფერია.","There is nothing to remove."),
        [TextId.Protected] = ("საათი ამ ასლის წაშლას არ უშვებს.","The watch does not allow this copy to be removed."),

        [TextId.ConfirmWrite] = ("ჩაიწეროს ქართული შრიფტები საათზე?","Write the Georgian fonts to the watch?"),
        [TextId.ConfirmRestore] = ("დაბრუნდეს Garmin-ის ორიგინალი შრიფტები?","Put Garmin's original fonts back?"),
        [TextId.ConfirmRemove] = ("წაიშალოს მომლოდინე ასლი საათიდან?","Remove the waiting copy from the watch?"),
        [TextId.ConfirmFonts] = ("შრიფტები: {0}.","Fonts: {0}."),
        [TextId.TickSynced] = ("საათი სინქრონიზებულია Garmin Connect-თან","The watch is synced with Garmin Connect"),
        [TextId.TickBattery] = ("ბატარეა მინიმუმ 50%-ია","The battery is at 50% or more"),
        [TextId.TickExpress] = ("Garmin Express დახურულია","Garmin Express is closed"),
        [TextId.TickUpdates] = ("საათის ავტომატური განახლება გამორთულია","Automatic updates are off on the watch"),
        [TextId.ExpressRunning] = ("Garmin Express ჩართულია. დახურეთ ის, მისი ხატულაც ამოცანების ზოლის მარჯვენა კუთხეში.",
            "Garmin Express is running. Close it, also its icon next to the Windows clock."),
        [TextId.OtherSoftware] = ("ეს პროგრამული ვერსია არ არის გამოცდილი. შრიფტები ნაცნობია.","This software version is untested. The fonts are the known ones."),
        [TextId.TickOtherSoftware] = ("მესმის და მინდა გაგრძელება","I understand and want to continue"),
        [TextId.StayConnected] = ("არ გამოაერთოთ საათი, სანამ პროგრამა არ გეტყვით.","Do not unplug the watch until the app says so."),

        [TextId.CannotClose] = ("პროგრამა საათთან მუშაობს. დაელოდეთ დასრულებას.","The app is working with the watch. Wait until it has finished."),
        [TextId.NotAnswering] = ("საათი ორი წუთია არ პასუხობს. შეგიძლიათ დახუროთ პროგრამა. არ გადატვირთოთ საათი: ხელახლა შეაერთეთ, გახსენით პროგრამა და დააჭირეთ „საათის წაკითხვას“.",
            "The watch has not answered for two minutes. You can close the app. Do not restart the watch: reconnect it, open the app and press Read watch."),
        [TextId.AboutPurpose] = ("საათის შეტყობინებებს ქართულ ასოებს უმატებს. ცვლის საათის სამ შრიფტს და შეუძლია Garmin-ის ორიგინალების დაბრუნება.",
            "Adds Georgian letters to the watch's notifications. It changes three of the watch's fonts and can put Garmin's originals back."),
        [TextId.AboutUnofficial] = ("არაოფიციალური პროგრამა, რომელიც Garmin-თან დაკავშირებული არ არის. იყენებთ საკუთარი პასუხისმგებლობით. მუშაობს მხოლოდ Instinct 3 AMOLED 50 mm-ზე.",
            "An unofficial app, not connected with Garmin. Use it at your own risk. It works only with the Instinct 3 AMOLED 50 mm."),
        [TextId.AboutPrivacy] = ("პროგრამა ინტერნეტს არ იყენებს. Garmin-ის შრიფტები და მათი ასლები მხოლოდ ამ კომპიუტერში რჩება. ნუ გააზიარებთ მათ.",
            "The app never goes online. Garmin's fonts and their backups stay on this PC. Do not share them."),
        [TextId.AboutProject] = ("სახელმძღვანელო, ახალი ვერსიები და კითხვები:","Guide, new versions and questions:"),
        [TextId.AboutLicences] = ("ქართული ასოები: Noto Sans Georgian (SIL Open Font License 1.1). დაფუძნებულია სამ პროექტსა და .NET-ზე, ყველა MIT ლიცენზიით:",
            "Georgian letters: Noto Sans Georgian (SIL Open Font License 1.1). Based on three projects and .NET, all under the MIT License:")
    };
}
