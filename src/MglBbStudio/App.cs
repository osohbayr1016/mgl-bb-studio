using System;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using MglBb.Infra;

namespace MglBb
{
    /// <summary>
    /// «MGL ББ» — тусдаа ribbon таб.  Үндсэн MGL plugin-ий табыг («MGL») ХӨНДӨХГҮЙ.  OnStartup юу ч уншихгүй; ЦОРЫН ГАНЦ байнгын event =
    /// «Устгалтын анхааруулга» (<see cref="RevitSide.BbDeleteWatch"/>) — бусад нь товч дарах хүртэл Revit-ийн ажилд оролцохгүй.
    /// </summary>
    public sealed class App : IExternalApplication
    {
        public const string TabName = "MGL ББ";
        internal static string AssemblyPath;
        internal static UIControlledApplication Ui;

        public Result OnStartup(UIControlledApplication application)
        {
            Ui = application;
            Core.BbBarLayoutStyle.Loader = BbStore.LoadBarLayouts;   // зөвхөн оноолт — файлыг анх хэрэг болоход уншина
            AssemblyPath = Assembly.GetExecutingAssembly().Location;
            try
            {
                try { application.CreateRibbonTab(TabName); }
                catch (Autodesk.Revit.Exceptions.ArgumentException) { /* таб аль хэдийн бий */ }

                RibbonPanel drawings = application.CreateRibbonPanel(TabName, "Ажлын зураг");
                Add(drawings, "MglBbGenerate", "Ажлын зураг\nүүсгэх", typeof(Commands.GenerateCommand), "Г",
                    "Арматуртай дамнуруу, багана, цутгамал хана (ЦХ), хучилтын (доод, дээд үе) АРМАТУРЫН зургийг сурсан стандартаар үүсгэж хэмжээс, шошго, MRA тавина, хуудсанд байрлуулж түүврийг хувилна.  " +
                    "Рамын болон хэвний байгуулалт — «Хэвний зураг» товч.");
                Add(drawings, "MglBbFormwork", "Хэвний\nзураг", typeof(Commands.FormworkCommand), "▦",
                    "Арматургүй зураг, түвшнээр: РАМЫН БАЙГУУЛАЛТ (багана, дамнуруу, тэнхлэгийн гинж, марк — 3- цуврал) ба ХУЧИЛТЫН ХЭВНИЙ БАЙГУУЛАЛТ " +
                    "(давхцуулсан огтлолтой — 7- цуврал).  Гишүүн сонгохгүй — цонхонд түвшнээ сонгоод «Эхлүүлэх».");
                Add(drawings, "MglBbAnnotate", "Стандартаар\nтэмдэглэх", typeof(Commands.AnnotateCommand), "Т",
                    "Идэвхтэй (эсвэл сонгосон) огтлол, дэлгээс, хучилтын төлөвлөгөөнд хэмжээс, шошго, MRA-г сурсан стандартаар тавина (өмнөхийг солино).");
                Add(drawings, "MglBbDrawingFix", "Ажлын зураг\nзасах", typeof(Commands.DrawingFixCommand), "З",
                    "Сонгосон хуудас, viewport, дэлгээс, огтлолын ЗӨВХӨН зургийг (харагдацын template, масштаб, хэмжээс, шошго, MRA, түүвэр, хүрээ) хамгийн сүүлд " +
                    "баталсан утгаар (алтан загвар + алтан дүрэм) засна.  Арматур, гишүүнд хүрэхгүй — хүрэх байсан бол бүгдийг буцаана.  BB AI ч мөн үүнийг ашиглана.");
                Add(drawings, "MglBbBreaks", "Break\nline", typeof(Commands.BreakCommand), "≈",
                    "Дамнурууны огтлол: crop-ын зүүн/баруун ирмэгийг дайрсан хучилтад; дэлгээс: ирмэгийг дайрсан дамнуруу, баганад «DET-Symbol_Break_Line» тавина (өмнөхийг солино, гараар тавьсныг хөндөхгүй).");
                Add(drawings, "MglBbMarkTidy", "Хамааралгүй\nтэмдэг нуух", typeof(Commands.MarkTidyCommand), "Н",
                    "Дэлгээс (сонгосон / идэвхтэй; сонгоогүй бол төслийн бүх дэлгээс) бүрт тэр гишүүнд хамааралгүй огтлол, хэсэглэлийн тэмдгийг нууна.  Нэрэнд гишүүний тэмдэгтэй, эсвэл ижил хуудсанд байрласан харагдацынх үлдэнэ.  «Ажлын зураг үүсгэх» үүнийг автоматаар хийдэг.");
                Add(drawings, "MglBbTitleTop", "Гарчиг\nдээр", typeof(Commands.TitleTopCommand), "↑",
                    "Хуудсан дээрх харагдацын доор байгаа гарчгийг (view title) зүүн дээд буланд, зургийн дээр гаргана (аль хэдийн дээр байгааг хөндөхгүй).  Идэвхтэй хуудасны бүх харагдац; зөвхөн сонгосон viewport-ууд; эсвэл Project Browser-оос сонгосон хуудсууд.");
                Add(drawings, "MglBbEndSymbols", "Төгсгөлийн\nтэмдэг", typeof(Commands.EndSymbolCommand), "Ө",
                    "Дамнурууны дэлгээсэд арматурын төгсгөлийн тэмдгийг «Стандарт сурах»-аар сурсан дүрмээр тавина (тэмдэг, үе, ширхэг, эргэлт; өмнөхийг солино, гараар тавьсныг хөндөхгүй).");
                Add(drawings, "MglBbDimLine", "Шугамаар\nхэмжээс", typeof(Commands.DimLineCommand), "↔",
                    "Хоёр цэгээр шугам заахад түүнийг огтолсон элементүүдийн (тохиргооны ангилал: багана, хана, дамнуруу, тэнхлэг, түвшин …) нүүр / төвд нэг хэмжээсийн гинж тавина.  Нэрлэсэн тохиргоо хэдэн ч үүсгэж болно; «Давтах» бол Esc дарах хүртэл.");
                Add(drawings, "MglBbSchedules", "Түүвэр\nүүсгэх", typeof(Commands.ScheduleCommand), "Ү",
                    "Сонгосон дамнуруу, багана, ханын бетон ба арматурын түүврийг төсөлд байгаа өөр гишүүний түүврээс хувилж (нэр, шүүлтүүрийн тэмдэг сольж) хуудсанд байрлуулна.");

                RibbonPanel model = application.CreateRibbonPanel(TabName, "Арматур");
                Add(model, "MglBbBeamRebar", "Дамнурууны\nарматур", typeof(Commands.BeamRebarCommand), "Д",
                    "Төмөр бетон дамнуруунд (олон алгаслын, туслах дамнуруутай) арматур үүсгэнэ: компанийн хэв маяг (ЖИШЭЭ-1) эсвэл СП 52-101, LIRA-ийн As-аас санал.  " +
                    "Дахин ажиллуулахад өмнө үүсгэсэн арматурыг солино; гараар тавьсныг хөндөхгүй (сонголтоор солино).");
                Add(model, "MglBbColumnRebar", "Баганын\nарматур", typeof(Commands.ColumnRebarCommand), "Б",
                    "Төмөр бетон баганад (давхар бүрийн элемент) арматур үүсгэнэ: ажлын арматур периметрээр (дээд давхартай давхцал эсвэл зангилаанд L), " +
                    "гадна битүү хомут + C-хомут, доод / дээд нягт бүс.  Өмнө үүсгэснийг солино; гараар тавьсныг хөндөхгүй.");
                Add(model, "MglBbHiddenColRebar", "Далд баганын\nарматур", typeof(Commands.HiddenColRebarCommand), "ДБ",
                    "Цутгамал ханын уулзвар дахь Г, Т, + хэлбэрийн далд баганад (ДБ-…) арматур үүсгэнэ: гар бүрд нэг битүү хомут (төгсгөлд 100, дунд 200), " +
                    "булангийн ба завсрын саваа, C хомут; зөрүүлэг албомоор.  «Баганын арматур»-аас тусдаа хэрэгсэл.  Өмнө үүсгэснийг солино; гараар тавьсныг хөндөхгүй (сонголтоор солино).");
                Add(model, "MglBbSlabRebar", "Хучилтын\nарматур", typeof(Commands.SlabRebarCommand), "Ч",
                    "Тэмдэгтэй хучилтад доод, дээд үеийн арматур үүсгэнэ.  Бүтээцийн системээр: «Энгийн раман систем» — дээд үе зөвхөн үндсэн дамнуруу, ханын дээгүүр " +
                    "алгаслын 1/4 урттай; «Рам-холбоост систем» — дээд үе бүтэн тор; «Бүрэн цутгамал (ханан) систем» — дээд үе ханын дээгүүр, Ø12 а=150.  Дараа нь доод, дээд үеийн зургийг үүсгэж болно (хэвний байгуулалт — «Хэвний зураг» товч).");
                Add(model, "MglBbWallRebar", "Ханын\nарматур", typeof(Commands.WallRebarCommand), "Х",
                    "Цутгамал ханын (босоо эгнээ — давхар бүр) хоёр нүүрний тор, C хомут үүсгэнэ: давхар бүрд диаметр, алхмыг зааж өгнө.  Ø18 ба дээш — муфтээр, " +
                    "Ø16 ба доош — зөрүүлгээр; баганад / хөндлөн хананд зоолт, нээлхийн хүчитгэл, П саваа.  Өмнө үүсгэснийг солино; гараар тавьсныг хөндөхгүй.");
                Add(model, "MglBbRebarRole", "Арматурын\nүүрэг", typeof(Commands.RebarRoleCommand), "Ү",
                    "Арматур (бүлэг доторх арматурыг Tab-аар, эсвэл бүхэл бүлэг) сонгоод үүргийг заана: суурь, хана, багана, дамнуруу, хучилт эсвэл өөрөө нэмсэн үүрэг.  " +
                    "«Эдлэхүүн дэх байрлал эсвэл барилгын хэсэг» параметрт бичигдэж нэгдсэн түүврүүд үүгээр шүүнэ.");
                Add(model, "MglBbGroupRebar", "Арматур\nбүлэглэх", typeof(Commands.GroupRebarCommand), "G",
                    "Хучилт, ханын арматурыг засаж дуусаад дарна: идэвхтэй харагдац (эсвэл хуудсан дээрх харагдацууд)-ын арматурыг Revit бүлэгт оруулна — " +
                    "хучилт: доод / дээд үе тус бүр X ба Y чиг тусдаа; хана: гадна / дотор нүүр × хэвтээ / босоо, C хомут тусдаа.  Дахин дарахад шинэчилнэ.");
                Add(model, "MglBbHostFix", "Хост\nзасах", typeof(Commands.HostFixCommand), "Х",
                    "Арматур буруу гишүүнд хостлогдсон бол (жишээ нь туслах дамнурууны арматур тулгуур дамнуруунд) дэлгээс түүнийг харуулдаггүй.  " +
                    "Сонгосон арматур / гишүүд, эсвэл идэвхтэй огтлол, дэлгээсийн гишүүд (сонгоогүй бол бүх загвар) — арматурын тэнхлэг аль гишүүнд " +
                    "багтсанаар зөв хостыг олж, жагсаалтаар баталгаажуулаад шилжүүлнэ.");
                Add(model, "MglBbPartitionHide", "Partition-аар\nнуух", typeof(Commands.PartitionHideCommand), "P",
                    "Идэвхтэй харагдац, идэвхтэй хуудасны харагдацууд эсвэл Project Browser-оос сонгосон харагдац / хуудсанд хамааралгүй арматурыг " +
                    "хостоор биш Partition-аар нууна: нэрэн дэх гишүүний тэмдгийн Partition-тай арматур л харагдана.  Хост солигдсон ч зураг өөрчлөгдөхгүй, " +
                    "бусдын харагдацад хүрэхгүй.  Шинэ ажлын зураг үүсэхдээ аль хэдийн ингэж нуугдана — энэ товч өмнө үүсгэсэн зурагт.");

                Add(model, "MglBbTaskDraw", "Даалгавраас\nзураг", typeof(Commands.TaskDrawCommand), "Л",
                    "LIRA-д тооцоо хийгдсэн, «MGL Лира даалгавар»-аар инженер арматурын даалгавар өгсөн бол: сонгосон (эсвэл бүх) дамнуруу, баганын дэвтрийн хоосон нүдийг " +
                    "даалгавраар бөглөж, арматур үүсгээд «Ажлын зураг үүсгэх»-ийг тэдгээр гишүүдээр нээнэ.  Revit ба LIRA-ийн загварыг баганын байрлалаар тааруулна.");

                Add(model, "MglBbAlbum", "Албомын\nдүрэм", typeof(Commands.AlbumCommand), "А",
                    "Г1.000-1Г «Барилгын нэг маягийн бүтээц» Дэвтэр 1-ээс суралцсан арматурчлалын дүрэм: хайлт, заалт, PDF-ийн хуудас.  " +
                    "Арматур үүсгэх явцын анхааруулга дээр давхар товшиж холбогдох заалтыг нээнэ.");

                Add(model, "MglBbGolden", "Алтан\nдүрэм", typeof(Commands.GoldenCommand), "★",
                    "Барилга бүтээцийн зургийн алтан дүрэм: сурсан дүрэм бүрийг шалгаж «Баталсан» болговол түгжигдэнэ — шинэ жишээнээс суралцахад хөндөхгүй.  " +
                    "Дамнуруу, багана, хуудас ба түүвэр, хучилт, хана.");

                RibbonPanel shape = application.CreateRibbonPanel(TabName, "Загвар");
                Add(shape, "MglBbStairLink", "Шат\n(БА link)", typeof(Commands.StairLinkCommand), "Ш",
                    "Архитектурын (БА) link-ийн шатыг дагаж бүтээцийн шатыг «SFR-Шат,Цутгамал+Энгийн» Structural Framing-аар үүсгэнэ: марш бүр нэг элемент, " +
                    "тавцан нь маршийн үргэлжлэл (бетоны түүвэр ердийн дамнуруу шиг).  Link, шатнуудыг өөрөө олно — «Үүсгэх» дарахад л болно.  " +
                    "Дахин дарахад өмнө үүсгэснээ шинэчилнэ; гараар хийсэн шатыг хөндөхгүй.");
                Add(shape, "MglBbStairFollow", "Шат\n(Stair-аас)", typeof(Commands.StairFollowCommand), "⇗",
                    "Шатаа Revit-ийн Stair-аар ердийнхөөрөө зурна; энэ товч тэр Stair-ийг дагасан ББ шат (Structural Framing / Floor) үүсгэнэ — бетоны түүвэрт " +
                    "дам нуруу, хавтан шиг орно, шүргэсэн бетон хавтан, дам нуруу, багана, ханатай Join болно.  Дараа нь Stair-аа засахад ББ шат өөрөө шинэчлэгдэнэ; " +
                    "Stair нь хуудсан дээрх харагдацад нуугдана.");
                Add(shape, "MglBbLinkModel", "Link-ээс\nзагвар", typeof(Commands.LinkModelCommand), "⇄",
                    "Revit link-ийг (байгаа эсвэл «Link нэмэх…»-ээр шинээр) дагаж багана, дам нуруу, хана (хаалга, цонхны нүхтэй), хавтан, суурийг ТАНЫ файлын төрөл, " +
                    "түвшингээр яг тэр байранд үүсгэнэ.  Link-ийн төрөл бүрд таны ижил хэмжээтэй төрлийг өөрөө олно; байхгүй бол таны төрлөөс шинэ хэмжээ эсвэл link-ийн төрөл.  " +
                    "Дахин дарахад зөвхөн шинэ элементүүдийг нэмнэ; гараар хийснийг давхардуулахгүй.");
                Add(shape, "MglBbLiraModel", "LIRA →\nЗагвар", typeof(Commands.LiraModelCommand), "L",
                    "LIRA-ийн тооцооны загварын (.fep) огтлолыг адилтгаж Revit-д багана, дамнуруу, хучилт, хана үүсгэнэ: тэгш өнцөгт бетон — «LIRA b×h» төрөл, " +
                    "ган (Ⅰ, швеллер, хоолой, RHS …) — LIRA-ийн хэлбэрээр шинэ family, хавтан — зузаанаараа хучилт / хана.  Тэнхлэг, эргэлт, давхрын түвшин LIRA-аар; " +
                    "Comments-д LIRA-ийн FE дугаар.  Дахин дарахад өмнө үүсгэснээ солино.");
                Add(shape, "MglBbLiraCheck", "LIRA\nшалгалт", typeof(Commands.LiraCheckCommand), "✓",
                    "Инженерийн Revit загварын багана, дамнуруу, хучилт, ханын огтлолыг LIRA-ийн тооцооны загвартай (.fep) тулгана: b×h, эргэлт (тэгш хэмгүй ган профилийн " +
                    "эсрэг тал ч), гангийн огтлолын талбай, хавтангийн зузаан, LIRA-д байгаа ч Revit-д алга / эсрэгээрээ.  Координатын шилжилтийг өөрөө олно.  " +
                    "Загвар өөрчлөгдөхгүй — харагдацад өнгө, Excel, зөрсөнийг сонгох.");

                RibbonPanel tools = application.CreateRibbonPanel(TabName, "Шүүлт");
                Add(tools, "MglBbRatio", "Арматурын\nхарьцаа", typeof(Commands.RatioCommand), "%",
                    "Сонгосон (сонгоогүй бол бүх) багана, дамнуруу, хана, хучилт, суурийн бетоны эзлэхүүн ба түүнд хостлогдсон арматурын жинг уншиж элемент бүрийн кг/м³ ба μ %-ийг тооцно; " +
                    "ижил ангиллын медиан, ижил тэмдгийн дунджтай харьцуулж зөрсөн элементийг сонгоно; Excel (элемент, ангилал, тэмдэг).");
                Add(tools, "MglBbFilter", "Параметрээр\nшүүх", typeof(Commands.FilterCommand), "Ш",
                    "Нэрлэсэн шүүлтүүр (ангилал, ≤ 3 параметрийн нөхцөл, харагдацын төрөл) хадгалж, идэвхтэй харагдацын элементүүдийг нэг товшилтоор сонгоно эсвэл түр тусгаарлана.  Цонх нээлттэй үлдэнэ.");
                Add(tools, "MglBbColor", "Өнгөөр\nялгах", typeof(Commands.ColorCommand), "●",
                    "Ижил төрлийн дамнуруу, багана, хана, хучилт, суурийг байгуулалт, огтлол, 3D харагдацад нэг өнгөөр будна.  Өнгө: LIRA-ийн загвар (.fep — огтлол бүрийн өнгө), " +
                    "Excel / CSV (нэр ↔ өнгө) эсвэл автомат; нэр, огтлолын хэмжээгээр тааруулна.  View filter-ээр («MGL Өнгө · …») — элемент өөрчлөгдөхгүй, «Өнгө арилгах»-аар авна.");

                // «Устгалтын түүх» товч хэрэглэгчийн хүсэлтээр хасагдсан (2026-11-10) — Delete-ийн анхааруулга (BbDeleteWatch) хэвээр ажиллана.

                RibbonPanel ai = application.CreateRibbonPanel(TabName, "AI");
                Add(ai, "MglBbAiBridge", "AI\nгүүр", typeof(Commands.AiBridgeCommand), "AI",
                    "Claude (Code / Desktop) ББ-ийн хэрэгслийг ярианы командаар дуудах локал гүүрийг асаана / унтраана (анхдагчаар унтраалттай, зөвхөн энэ компьютер, токентой).  " +
                    "«C блокийн ДН-1…ДН-9-д LIRA-ийн даалгавраар арматур тавиад зургийг нь гарга» — агент алхмуудыг дараалуулж тайлагнана; таны утга, алтан дүрэм хөндөгдөхгүй.");

                RibbonPanel learn = application.CreateRibbonPanel(TabName, "Стандарт");
                Add(learn, "MglBbLearn", "Стандарт\nсурах", typeof(Commands.LearnCommand), "С",
                    "Энэ төслийн аль хэдийн зурсан дамнуруу, багана, хана, хучилтын ажлын зургаас (дэлгээс, огтлол, хуудас, түүвэр) зургийн стандартыг уншиж хадгална.");
                Add(learn, "MglBbSettings", "Тохиргоо", typeof(Commands.SettingsCommand), "⚙",
                    "Ажлын зураг ба стандартаар тэмдэглэхэд хэрэглэх арматурын шошго, хомутын шошго, MRA-ийн төрлийн option.  «Үндсэн» = сурсан стандарт; шинэ option үүсгэж хадгалаад төсөл бүрт өөр option сонгож болно.");
                Add(learn, "MglBbIssues", "Асуудал\nШийдэл", typeof(Commands.IssuesCommand), "А",
                    "«Асуудал – Шийдэл» Excel: шийдэгдээгүй мөр бүрийн харагдац руу очих, «Шийдсэн» болгох, Excel нээх.");
            }
            catch (Exception ex)
            {
                // Ribbon үүсгэж чадсангүй — Revit-ийг саатуулахгүй, үндсэн plugin-д нөлөөлөхгүй.
                try { File.AppendAllText(Path.Combine(Paths.Root, "startup-error.txt"), DateTime.Now.ToString("o") + " " + ex + Environment.NewLine); }
                catch { }
            }
            // Хоёр дахь байнгын event: дагагчтай Stair өөрчлөгдөхөд ББ шатыг шинэчлэх (дагагчгүй загварт юу ч хийхгүй).
            try { RevitSide.BbStairFollow.Init(application); } catch { }
            try { RevitSide.BbDeleteWatch.Init(application); }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(Paths.Root, "startup-error.txt"), DateTime.Now.ToString("o") + " " + ex + Environment.NewLine); }
                catch { }
            }
            // «AI гүүр»-ийг товчгүй асаах — ЗӨВХӨН тэр процессын орчны хувьсагч MGL_BB_AI_BRIDGE=1 үед (хэрэглэгч 2026-11-11: «миний оролцоогүй
            // гаргаж оруулаад» — Revit-ийг дахин асаахад гүүр асах ёстой).  Бусад Revit-д (хувьсагчгүй) анхдагчаар унтраалттай хэвээр.
            try { if (Environment.GetEnvironmentVariable("MGL_BB_AI_BRIDGE") == "1") BbAiBridge.Start(); }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(Paths.Root, "startup-error.txt"), DateTime.Now.ToString("o") + " ai-bridge " + ex.Message + Environment.NewLine); }
                catch { }
            }
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            try { if (BbAiBridge.Running) BbAiBridge.Stop(); } catch { }
            return Result.Succeeded;
        }

        private static void Add(RibbonPanel panel, string name, string text, Type command, string glyph, string tooltip)
        {
            var data = new PushButtonData(name, text, AssemblyPath, command.FullName)
            {
                ToolTip = tooltip,
                LargeImage = Icons.Glyph(glyph, 32),
                Image = Icons.Glyph(glyph, 16),
            };
            panel.AddItem(data);
        }
    }

    internal static class Paths
    {
        public static string Root
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MGL", "BbStudio");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }
    }
}
