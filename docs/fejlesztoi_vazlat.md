# Fejlesztői dokumentáció — vázlat

A kód 2026. november 28-i állapota alapján. Ez váz és ténygyűjtemény: a szöveget te írod meg.
Oldalszámok becslések (összesen kb. 30 oldal). **[A]** = kötelező, **[B]** = ha marad idő.

---

## 3.1 Követelmények és specifikáció **[A]** (3 oldal)

**Funkcionális követelmények**
- Mappa vagy teljes meghajtó elemzése, megszakítható módon
- Fájlok kategorizálása: ideiglenes, nagy, régen nem használt, duplikált
- Javaslat fájlonként indoklással: Keep / Review / Archive / Delete
- Letöltött fájlok forrás URL-jének megjelenítése
- Keresés fájlnévre, kijelölés egyenként vagy javaslat szerint
- Törlés a Lomtárba, fájlonkénti jelentéssel; az utolsó törlés visszavonása
- AI-takarítás állítható szigorúsággal
- Neurális háló tanítása a felhasználó döntéseiből
- Az elemzési küszöbök szerkesztése és mentése

**Nem funkcionális követelmények**
- Biztonság: nincs törlés jóváhagyás nélkül, nincs végleges törlés, védett helyek
- Hibatűrés: nem olvasható mappa vagy sérült naplósor nem állítja le a programot
- Reszponzív felület: hosszú műveletek háttérszálon
- A beolvasás nem módosítja a fájlok utolsó hozzáférési idejét
- Minden adat helyben marad

**Ábra:** használatieset-diagram (elemzés, kijelölés, törlés, visszavonás, tanítás, modell betanítása, AI-takarítás).
**Érdemes:** táblázat, amely a témabejelentő ígéreteit összeveti a megvalósítással.

## 3.2 Fejlesztői környezet **[A]** (1 oldal)
- C#, .NET 8 SDK, Windows
- Avalonia 12.1.1 (+ DataGrid, Fluent téma), CommunityToolkit.Mvvm 8.4.2
- xUnit 2.5.3, coverlet
- Parancsok: `dotnet build`, `dotnet test`, `dotnet run --project src/IntelliStorage.App`
- Indokold: miért Avalonia a WPF helyett, miért saját neurális háló (nincs natív függőség, seed mellett determinisztikus, tesztelhető — lásd `NeuralNetwork.cs`)

## 3.3 Architektúra **[A]** (3 oldal)

| Projekt / mappa | Felelősség |
|---|---|
| Core/Scanning | könyvtárfa bejárása, mintavételezés |
| Core/Analysis | kategóriák, küszöbök |
| Core/Duplicates | tartalom szerinti duplikátumkeresés |
| Core/Recommendations | szabályalapú javaslat, `AiOpinion` |
| Core/Learning | jellemzők, háló, tanítás, tanítóadatok |
| Core/Safety | védett helyek, törlés, AI-takarítás |
| Core/RecycleBin | Lomtár olvasása, visszaállítás, törlések mérése |
| Core/IO | hozzáférési időt őrző olvasás, törlés, előnézet, naplózás |
| App | Avalonia felület (MVVM) |
| Core.Tests | xUnit tesztek |

- A Core nem függ a felülettől
- Tesztelhetőséget adó interfészek: `IDeletableFileSystem`, `IProgramDirectoryProbe`, `IFeatureSpace`, `IFeatureMap`, `IFolderPickerService`
- **Ábra:** komponensdiagram; folyamatábra az elemzés lépéseiről (`MainViewModel.AnalyzeAsync`):
  beolvasás → hozzáférési előzmény mentése → duplikátumkeresés → kategorizálás → javaslat → háló értékelése → pillanatkép mentése → táblázat

## 3.4 Adatmodell **[A]** (2 oldal)
- `FileEntry(FullPath, SizeBytes, LastAccessTimeUtc, LastWriteTimeUtc, Extension, DownloadSourceUrl?)`
- `ScanCategory` (flags): None, Other, Temp, LargeFile, StaleFile, Duplicate, Downloaded
- `AnalyzedFile`, `DuplicateGroup(Hash, Files)`, `Recommendation(File, Action, Reason)`
- `FileFacts`: nyers tények a hálóhoz — nem kész jellemzővektor, így a jellemzők változhatnak a címkék elvesztése nélkül
- `TrainingExample`: döntés ideje, tények, címke, a háló előzetes tippje, réteg, súly, sémaverzió
- **Ábra:** osztálydiagram

## 3.5 Fájlrendszer bejárása **[A]** (2 oldal) — `Scanning/FileSystemScanner.cs`, `IO/AccessTimeSafeReader.cs`
- Teljes bejárás: mélységi. Korlátozott bejárás: véletlen mappa + kevert fájlsorrend
- A minta **nem egyenletes** (a kevés fájlt tartalmazó mappák felülreprezentáltak)
- Junction és szimbolikus mappalink nincs követve (dupla bejárás, ál-duplikátum, végtelen ciklus)
- Szűrés bejárás közben (`SkipDirectory`, `SkipFile`)
- Felhőben tárolt (Offline) fájlt nem nyit meg
- Mark of the Web: `Zone.Identifier` stream `HostUrl=` sora
- Hozzáférési idő megőrzése két rétegben: `SetFileTime(-1)`, majd lezáráskor visszaállítás

## 3.6 Szabályalapú elemzés **[A]** (3 oldal)

**Kategóriák** (`AnalysisEngine`): Temp = ismert útvonalrészlet; LargeFile ≥ 500 MB; StaleFile ≥ 180 napja nem használt; Duplicate = duplikátumcsoport tagja; Downloaded = van letöltési forrás URL-je. A küszöbök szerkeszthetők.

**Javaslati szabályok** (`RecommendationEngine`, sorrendben):

| Feltétel | Javaslat |
|---|---|
| duplikátumcsoport tagja | a csoport döntése (lent) |
| Temp + Stale | Delete |
| Temp | Review |
| Downloaded + Large + Stale | Delete |
| Downloaded + Large | Review |
| Large + Stale | Archive |
| Stale | Review |
| Large | Keep |
| egyéb | Keep |

**Duplikátumkeresés** (`DuplicateFinder`): méret szerinti csoportosítás → SHA-256 az első 64 KB-ra → teljes SHA-256.
Indokold a háromlépcsős szűrést; **ábra:** folyamatábra. Érdemes mérni a futási időt.

**Megtartandó példány:** nem letöltött → legrégebbi módosítás → rövidebb útvonal → ábécé.
Ha a csoport egyik tagja védett helyen van, mindegyik Review.

## 3.7 Tanulórendszer **[A]** (6 oldal) — `Learning/`
**Jellemzők: 19 db**
- 15 fájlonkénti (`FeatureExtractor`): log méret; napok a hozzáférés és a módosítás óta; temp/large/stale jelző; 7 típuscsoport (one-hot); útvonalmélység; van-e letöltési forrás
- 4 mappakörnyezeti (`FolderFeatureSpace`): címkék száma és megtartási arány a mappában és a szülő részfájában
- A fájl saját válasza kimarad a statisztikából; az arány a globális arány felé húzott (prior erőssége 5)

**Háló** (`NeuralNetwork`): 19 → 16 → 8 → 1 (465 paraméter); ReLU, kimeneten szigmoid = P(törölné); He-inicializálás

**Tanítás** (`NetworkTrainer`): teljes batch, Adam, súlyozott bináris keresztentrópia, L2 = 0,001, tanulási ráta 0,01, max. 1500 epoch, korai leállás 100 epoch türelemmel, seed 42, osztálykiegyensúlyozás. Feltétel: legalább 20 címke, osztályonként 5.
Írd le a képleteket (előreterjesztés, veszteség, visszaterjesztés, Adam).

**Kiértékelés** (`CrossValidator`): rétegzett 5-szörös keresztvalidáció, a jellemzőtér minden körben újraillesztve (adatszivárgás ellen); összevetés a többségi alapvonallal (+5 százalékpont).

**Tanítóadat-gyűjtés:** `StratifiedSampler` rétegei: Temp, LargeStale, Large, Stale, Other; mintavételi súly. A „Skip” nem ment címkét.

**Mérés éles használatban:**
- `AgreementTracker`: utolsó 50 döntés, legalább 10
- `DeletionMatcher`: csak a törlés **előtt** rögzített jóslat számít; a program saját törlései kimaradnak
- `$I` fájl formátuma (`RecycleBinInfoFile`): verzió, méret, törlési idő, útvonal — **ábra:** bájtkiosztás

**Kísérletek:** `SyntheticUser` és `--seed-demo`. A README szerinti számok (95% kitalált adaton, 60–70% valós fájlokon) **szabályt tanult modellre** vonatkoznak, nem valódi felhasználóra. Futtasd újra, mielőtt idézed. **[B]** tanulási görbe címkeszám és zaj szerint.

## 3.8 Biztonságos törlés **[A]** (3 oldal) — `Safety/`, `RecycleBin/`
- `ProtectedPaths`: rendszermappák; AppData (cache-mappák kivételével); a program saját adatai; rendszermeghajtó gyökerében lévő fájlok; Lomtár
- `ProgramDirectoryProbe`: natív könyvtár (`.dll` stb.) a mappában vagy 3 szinttel feljebb; magányos `.exe` nem számít
- `DeletionRunner`: Deleted / Protected / Missing / InUse / Failed; egy hiba nem állítja le a többit
- `SHFileOperation` + `FOF_ALLOWUNDO`, STA szálon
- `RecycleBinRestorer`: visszaállítás felülírás nélkül
- `AiCleanupRunner` + `CleanupPolicy`: küszöb = 1 − (szigorúság/100) × 0,5; 0-nál semmit nem töröl, 50-nél 75%, 100-nál 50%
- **Ábra:** szekvenciadiagram a törlésről és a visszavonásról

## 3.9 Tárolt adatok **[A]** (1 oldal)
Alapértelmezett hely: `<a program meghajtója>\IntelliStorage\`; az adatmappa a felületen módosítható.

| Fájl | Tartalom |
|---|---|
| `ai-settings.json` | adatmappa, Lomtár-figyelés |
| `analysis-settings.json` | küszöbök, temp útvonalrészletek |
| `training-data.jsonl` | a felhasználó döntései |
| `model.json` | súlyok és metaadatok (atomi csere mentéskor) |
| `scan-snapshots.tsv` | beolvasott fájlok tényei és a jóslat |
| `access-history.tsv` | hozzáférési idők változásai |
| `deletion-outcomes.tsv` | megfigyelt saját törlések |
| `app-deletions.tsv` | a program által törölt útvonalak |

## 3.10 Felhasználói felület **[A]** (2 oldal)
- `MainViewModel` (Analysis fül), `AiViewModel` (AI fül), `RecommendationRow`, `TrainCard`
- `[RelayCommand]` parancsok, `CanExecute`, adatkötés
- `ScanCoordinator`: egyszerre egy beolvasás a két fülön
- `SafeFileOpener` + `PreviewPolicy`: másolatot nyit meg, programot és szkriptet soha, max. 2 GB
- **Ábra:** képernyőtervek / képernyőképek

## 3.11 Tesztelés **[A]** (3 oldal)
`dotnet test`, 2026. 11. 28.: **364 teszt, 364 sikeres.**

| Terület | Tesztek |
|---|---|
| Beolvasás, olvasás, előnézet | 48 |
| Elemzés, duplikátum, javaslat | 33 |
| Tanulórendszer | 153 |
| Előzmények és törlések megfigyelése | 60 |
| Védett helyek és törlés | 70 |

- Emeld ki: numerikus gradiens-ellenőrzés a kézzel írt visszaterjesztéshez (`NetworkTrainerTests.BackPropagation_MatchesNumericalGradients`), adatszivárgás elleni tesztek (`FeatureLeakageTests`), a törlés interfész mögött (`IDeletableFileSystem`)
- A nézetmodellekre és a felületre **nincs automatikus teszt** → **kézi tesztjegyzőkönyv** kell (funkció, lépések, elvárt és kapott eredmény): elemzés, megszakítás, keresés, kijelölés, törlés, visszavonás, védett fájl, tanítás, modell betanítása, AI-takarítás
- **[B]** lefedettségi adat coverlettel

## 3.12 Ismert korlátok **[A]** (1 oldal)
- A letöltés ténye csak NTFS-en, a `Zone.Identifier` stream meglétekor ismerhető fel
- Az archiválás csak javaslat
- A visszavonás csak az aktuális munkamenetben működik
- Az utolsó hozzáférési idő Windows alatt késve frissülhet vagy ki lehet kapcsolva
- A mintavételezés nem egyenletes
- A modell egy felhasználó kevés címkéjéből tanul
- A `access-history.tsv` adatait a háló még nem használja jellemzőként
