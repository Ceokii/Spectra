using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Spectra
{
    /// <summary>
    /// All UI lives on world-space canvases inside the cockpit, so the same layout works in VR and on a monitor.
    /// Main screen (menus, cards) floats ~2.7 m ahead, the HUD is projected low on the canopy, small displays sit on the console.
    /// </summary>
    public class UIManager : MonoBehaviour
    {
        public Transform eyeAnchor;     // cockpit eye point (rider child)

        GameManager _game;
        SpectraAssets _a;
        SpectraInput _input;
        TMP_FontAsset _display, _body;

        Canvas _main, _hud, _console;
        RectTransform _menu, _settings, _howto, _devices, _intro, _clear, _failure, _results, _pause;
        RectTransform _activeScreen, _vest, _orbit;
        TextMeshProUGUI _logo, _vestRule, _vestResult, _vestTitle;
        MenuList _vestList;
        float _screenAge;
        bool _testingMotion;
        int _lastCue;
        TextMeshProUGUI _cueBadge;
        MenuList _activeMenu;
        readonly Dictionary<RectTransform, CanvasGroup> _groups = new Dictionary<RectTransform, CanvasGroup>();
        RectTransform _returnTo;

        MenuList _menuList, _settingsList, _devicesList, _pauseList, _resultsList;
        TextMeshProUGUI _footer, _records, _deviceMini, _devicesText;
        TextMeshProUGUI _introSector, _introTitle, _introRule, _introExample, _countdown;
        TextMeshProUGUI _clearTitle, _clearStats;
        TextMeshProUGUI _resultsGrade, _resultsScore, _resultsStats, _resultsTable, _resultsRank;
        TextMeshProUGUI _howtoTitle, _howtoBody, _howtoPage;
        int _howtoIndex;

        // HUD
        CanvasGroup _hudGroup;
        readonly List<Image> _integrityCells = new List<Image>();
        RectTransform _integrityRow;
        TextMeshProUGUI _hudScore, _hudCombo, _hudProtocol, _hudHint, _hudSector, _hudTutorial, _hudSpeed;
        Image _hudDistanceFill;
        Image[] _gearCells;
        readonly List<Image> _streakPips = new List<Image>();
        readonly List<(TextMeshProUGUI t, float age)> _toasts = new List<(TextMeshProUGUI, float)>();
        RectTransform _toastRoot;
        bool _hudVisible;

        // console displays
        TextMeshProUGUI _conLeft, _conCenter, _conRight;
        Image _conGear;

        // ------------------------------------------------------------------ init
        public void Init(GameManager game)
        {
            _game = game;
            _a = SpectraAssets.I;
            _input = SpectraInput.I;
            _display = _a.displayFont;
            _body = _a.bodyFont;

            _main = UIKit.WorldCanvas("MainScreen", eyeAnchor, new Vector2(1800, 1050), 0.00176f);
            Place(_main.transform, new Vector3(0f, 0.04f, 2.3f));
            _hud = UIKit.WorldCanvas("HUD", eyeAnchor, new Vector2(1500, 360), 0.00155f);
            Place(_hud.transform, new Vector3(0f, -0.79f, 2.3f));
            _hudGroup = _hud.gameObject.AddComponent<CanvasGroup>();
            _console = UIKit.WorldCanvas("Console", eyeAnchor, new Vector2(1100, 260), 0.00052f);
            Place(_console.transform, new Vector3(0f, -0.395f, 0.56f));

            BuildMenu();
            BuildSettings();
            BuildHowTo();
            BuildDevices();
            BuildVest();
            BuildIntro();
            BuildClear();
            BuildFailure();
            BuildResults();
            BuildPause();
            BuildHud();
            BuildConsole();

            _countdown = UIKit.Text(_main.transform, "", 260, _display, Color.white);
            _countdown.characterSpacing = 10;
            SetHudVisible(false, true);
        }

        void Place(Transform t, Vector3 local)
        {
            t.localPosition = local;
            t.localRotation = Quaternion.LookRotation(local.normalized == Vector3.zero ? Vector3.forward : local.normalized, Vector3.up);
        }

        RectTransform Screen(string name)
        {
            var rt = UIKit.Stretch(name, _main.transform);
            var g = rt.gameObject.AddComponent<CanvasGroup>();
            g.alpha = 0f;
            _groups[rt] = g;
            rt.gameObject.SetActive(false);
            return rt;
        }

        TextMeshProUGUI Label(Transform parent, string text, float size, TMP_FontAsset font, Color color, Vector2 anchor, Vector2 pos,
            Vector2 boxSize, TextAlignmentOptions align = TextAlignmentOptions.Center, float spacing = 0f)
        {
            var box = UIKit.Box("T", parent, anchor, pos, boxSize);
            var t = UIKit.Text(box, text, size, font, color, align);
            t.characterSpacing = spacing;
            return t;
        }

        // ------------------------------------------------------------------ main menu
        void BuildMenu()
        {
            _menu = Screen("Menu");
            var c = new Vector2(0.5f, 0.5f);
            var basePanel=UIKit.Panel("Flight",_menu,c,new Vector2(0,15),new Vector2(1720,940));
            var sky=UIKit.Box("Aurora",basePanel,c,new Vector2(423,84),new Vector2(854,725));
            UIKit.Image(sky,UIKit.Glow,new Color(0.19f,0.24f,0.75f,0.36f));
            for(int i=0;i<60;i++)
            {
                float a=i*Mathf.PI/30;
                var d=UIKit.Box("Dial",sky,c,new Vector2(Mathf.Sin(a),Mathf.Cos(a))*327,new Vector2(i%5==0?4:2,i%5==0?17:7));
                d.localRotation=Quaternion.Euler(0,0,-i*6);
                UIKit.Image(d,null,new Color(0.72f,0.81f,1,0.45f));
            }
            _orbit=UIKit.Box("SpectralOrbit",sky,c,Vector2.zero,new Vector2(702,702));
            _orbit.gameObject.AddComponent<SpectralOrbit>().raycastTarget=false;
            var edge=UIKit.Box("Rule",basePanel,c,new Vector2(6,0),new Vector2(2,794));
            UIKit.Image(edge,null,UIKit.Edge);
            Label(basePanel,"ОРБИТАЛЬНЫЙ ПОЛЁТ    /    05 СЕКТОРОВ",26,_body,UIKit.Accent,c,new Vector2(-421,394),new Vector2(740,45),TextAlignmentOptions.Left,6);
            _logo=Label(basePanel,"SPECTRA",123,_display,Color.white,c,new Vector2(-424,292),new Vector2(755,156),TextAlignmentOptions.Left,-3);
            _logo.textWrappingMode=TextWrappingModes.NoWrap;
            _logo.fontStyle=FontStyles.Italic;
            var listRt=UIKit.Box("Navigation",basePanel,c,new Vector2(-425,-68),new Vector2(746,540));
            _menuList = listRt.gameObject.AddComponent<MenuList>();
            _menuList.FontSize=36;
            _menuList.RowHeight=88;
            _menuList.Build(new[]
            {
                new MenuList.Item { label = "НАЧАТЬ ЗАБЕГ", confirm = () => { Hide(); _game.StartRun(); }, hint = "5 секторов · около 10–12 минут" },
                new MenuList.Item { label = "СЛОЖНОСТЬ", value = () => _game.Settings.difficulty == Difficulty.Easy ? "ЛЁГКАЯ" : "НОРМА",
                    adjust = d => { _game.Settings.difficulty = _game.Settings.difficulty == Difficulty.Easy ? Difficulty.Normal : Difficulty.Easy; _game.Settings.NotifyChanged(); },
                    hint = "Лёгкая сложность даёт 10 единиц целостности вместо 8" },
                new MenuList.Item { label = "КАК ИГРАТЬ", confirm = () => ShowScreen(_howto, null), hint = "Управление и правила Врат" },
                new MenuList.Item { label = "УСТРОЙСТВА", confirm = () => ShowScreen(_devices, _devicesList), hint = "Проверка жилета, платформы и руля" },
                new MenuList.Item { label = "НАСТРОЙКИ", confirm = () => { _returnTo = _menu; ShowScreen(_settings, _settingsList); }, hint = "Звук, платформа, вибрация, графика" },
                new MenuList.Item { label = "ВЫХОД", confirm = () => _game.QuitGame(), hint = "Завершить полёт и закрыть игру" },
            }, _display, _body);
            _records=Label(basePanel,"",29,_body,UIKit.Ink,c,new Vector2(429,-289),new Vector2(730,60),TextAlignmentOptions.Center,3);
            _deviceMini=Label(basePanel,"",26,_body,UIKit.InkDim,c,new Vector2(429,-379),new Vector2(790,118),TextAlignmentOptions.Center);
            var foot=UIKit.Box("Guide",_main.transform,c,new Vector2(0,-499),new Vector2(1410,52));
            UIKit.Image(foot,UIKit.Rounded,UIKit.Glass);
            _footer=UIKit.Text(foot,"",27,_body,UIKit.InkDim);
            _menuList.HintText=Label(basePanel,"",27,_body,UIKit.InkDim,c,new Vector2(-424,-389),new Vector2(746,91),TextAlignmentOptions.Left);
        }

        string RecordsText()
        {
            var board=_game.Board.entries;
            if(board.Count==0) return "07 ЦВЕТОВ     /     54 ВРАТ";
            var best=board[0];
            return $"РЕКОРД   <color=#FFB45D>{best.score:N0}</color>     /     {best.accuracy*100:0}% ТОЧНОСТИ";
        }

        // ------------------------------------------------------------------ settings
        void BuildSettings()
        {
            _settings = Screen("Settings");
            var c = new Vector2(0.5f, 0.5f);
            var panel = UIKit.Panel("P", _settings, c, new Vector2(0, -20), new Vector2(1250, 900));
            Label(panel, "НАСТРОЙКИ", 54, _display, Color.white, new Vector2(0.5f, 1f), new Vector2(0, -60), new Vector2(1100, 80), TextAlignmentOptions.Left, 10);
            var listRt = UIKit.Rect("List", panel, Vector2.zero, Vector2.one, new Vector2(40, 90), new Vector2(-40, -120));
            _settingsList = listRt.gameObject.AddComponent<MenuList>();
            _settingsList.RowHeight = 67;
            _settingsList.FontSize = 34;
            var s = GameManager.I.Settings;
            string Pct(float v) => Mathf.RoundToInt(v * 100) + "%";
            float Step(float v, int d) => Mathf.Clamp01(Mathf.Round((v + d * 0.1f) * 10f) / 10f);
            _settingsList.Build(new[]
            {
                new MenuList.Item { label = "Музыка", value = () => Pct(s.musicVolume), adjust = d => { s.musicVolume = Step(s.musicVolume, d); s.NotifyChanged(); } },
                new MenuList.Item { label = "Звуковые эффекты", value = () => Pct(s.sfxVolume), adjust = d => { s.sfxVolume = Step(s.sfxVolume, d); s.NotifyChanged(); } },
                new MenuList.Item { label = "Платформа: вывод", value = () => s.motionOutput == MotionOutputMode.TwoDof ? "2-DOF" : s.motionOutput == MotionOutputMode.Futurift ? "FUTURIFT" : "ВЫКЛ",
                    adjust = d => { s.motionOutput = (MotionOutputMode)(((int)s.motionOutput + d + 3) % 3); s.NotifyChanged(); } },
                new MenuList.Item { label = "Платформа: сила", value = () => Pct(s.motionIntensity), adjust = d => { s.motionIntensity = Step(s.motionIntensity, d); s.NotifyChanged(); } },
                new MenuList.Item { label = "Жилет bHaptics", value = () => !s.haptics ? "ВЫКЛ" : s.localVest ? "МОТОРЫ" : "СОБЫТИЯ",
                    hint="События из bHaptics или резервный режим прямого управления моторами",
                    adjust = d => { int mode=((!s.haptics ? 2 : s.localVest ? 1 : 0)+d+3)%3; s.haptics=mode!=2; s.localVest=mode==1; s.NotifyChanged(); } },
                new MenuList.Item { label = "Сила жилета", value = () => Pct(s.vestPower), adjust = d => { s.vestPower = Step(s.vestPower, d); s.NotifyChanged(); }, hint="Интенсивность всех семи эффектов bHaptics" },
                new MenuList.Item { label = "Отдача руля G29", value = () => s.wheelForceFeedback ? "ВКЛ" : "ВЫКЛ", adjust = d => { s.wheelForceFeedback = !s.wheelForceFeedback; s.NotifyChanged(); } },
                new MenuList.Item { label = "Графика", value = () => s.quality == QualityLevel.High ? "ВЫСОКАЯ" : s.quality == QualityLevel.Medium ? "СРЕДНЯЯ" : "НИЗКАЯ",
                    adjust = d => { s.quality = (QualityLevel)(((int)s.quality + d + 3) % 3); s.NotifyChanged(); } },
                new MenuList.Item { label = "VR-шлем при запуске", value = () => s.vrEnabled ? "ВКЛ" : "ВЫКЛ", adjust = d => { s.vrEnabled = !s.vrEnabled; s.NotifyChanged(); },
                    hint = "Применяется при следующем запуске игры" },
                new MenuList.Item { label = "НАЗАД", confirm = () => Back() },
            }, _body, _body);
            _settingsList.HintText = Label(panel, "", 26, _body, UIKit.Accent, new Vector2(0.5f, 0f), new Vector2(0, 50), new Vector2(1150, 44), TextAlignmentOptions.Left);
        }

        void Back()
        {
            if (_returnTo == _pause) ShowPause();
            else if (_returnTo == _results) ShowScreen(_results, _resultsList);
            else ShowMenu();
        }

        // ------------------------------------------------------------------ how to play
        static readonly string[] HowTitles = { "УПРАВЛЕНИЕ", "ВРАТА И ПРОТОКОЛЫ", "ПЛАТФОРМА И ОЩУЩЕНИЯ" };

        string HowBody(int page)
        {
            switch (page)
            {
                case 0:
                    return
                        "<b>Руль G29</b> — ведёт <color=#7FD8FF>Ядро</color> по кольцу. Положение руля = место Ядра на кольце.\n" +
                        "<b>КПП 1–7</b> — цвет Ядра:  " + Dots() + "\n" +
                        "<b>Газ / тормоз</b> — скорость. Быстрее = больше очков, медленнее = больше времени подумать.\n" +
                        "<b>Options</b> — пауза,  <b>Share</b> — рекалибровка VR.\n\n" +
                        "<size=85%><color=#8A93A6>Клавиатура: A/D — Ядро, 1–7 или Q/E — цвет, W/S — газ/тормоз, Esc — пауза, F2 — эмулятор платформы.\n" +
                        "Геймпад: левый стик — направление Ядра, LB/RB — цвет, RT/LT — газ/тормоз.</color></size>";
                case 1:
                    return
                        "Каждые Врата — стена с цветными проёмами. Нужно <b>понять</b> цвет по подсказке в центре, <b>включить</b> его на КПП и <b>провести</b> Ядро в проём этого цвета.\n\n" +
                        $"<b>ПРЯМОЙ</b>  {UIKit.Dot(4)} — нужен этот цвет.\n" +
                        $"<b>СМЕШЕНИЕ</b>  {UIKit.Dot(1)} + {UIKit.Dot(3)} — цвет посередине: {UIKit.Dot(2)}\n" +
                        $"<b>РИТМ</b>  {UIKit.Dot(2)} → {UIKit.Dot(4)} → {UIKit.Dot(6)} — следующий шаг… (подумайте сами)\n" +
                        $"<b>ИНВЕРСИЯ</b>  <color=#{Spectrum.Hex(2)}>О</color> — противоположный: 1–7, 2–6, 3–5, 4–4\n" +
                        "<b>ЭХО</b>  ? — правильный ответ прошлых Врат.\n\n" +
                        "Ошибка или стена — минус целостность. 4 чистых прохода подряд — <color=#7FD8FF>РЕЗОНАНС</color>: бонус и +1 целостность.";
                default:
                    return
                        "Платформа 2-DOF наклоняется вместе с полётом:\n" +
                        "• газ — откидывает назад, тормоз — наклоняет вперёд;\n" +
                        "• повороты маршрута — крен; подъёмы и спуски — тангаж;\n" +
                        "• зоны турбулентности — тряска, удар о стену — резкий толчок.\n\n" +
                        "Жилет различает чистый проход, ошибку цвета, удар, резонанс, турбулентность, конец сектора и финиш. Проверка в меню «Устройства».\n\n" +
                        "<color=#8A93A6>Если укачивает — снизьте «Платформа: сила» в настройках. Камера в VR никогда не трясётся.</color>";
            }
        }

        static string Dots()
        {
            var s = "";
            for (int i = 1; i <= 7; i++) s += $"<color=#{Spectrum.Hex(i)}>{i}</color> ";
            return s;
        }

        void BuildHowTo()
        {
            _howto = Screen("HowTo");
            var c = new Vector2(0.5f, 0.5f);
            var panel = UIKit.Panel("P", _howto, c, new Vector2(0, -10), new Vector2(1500, 900));
            _howtoTitle = Label(panel, "", 54, _display, Color.white, new Vector2(0.5f, 1f), new Vector2(0, -70), new Vector2(1380, 80), TextAlignmentOptions.Left, 10);
            _howtoBody = Label(panel, "", 34, _body, UIKit.Ink, c, new Vector2(0, -20), new Vector2(1380, 640), TextAlignmentOptions.TopLeft);
            _howtoBody.lineSpacing = 18;
            _howtoPage = Label(panel, "", 28, _body, UIKit.Accent, new Vector2(0.5f, 0f), new Vector2(0, 50), new Vector2(1380, 44), TextAlignmentOptions.Center);
        }

        void RefreshHowTo()
        {
            _howtoTitle.text = HowTitles[_howtoIndex];
            _howtoBody.text = HowBody(_howtoIndex);
            _howtoPage.text = $"‹  {_howtoIndex + 1} / {HowTitles.Length}  ›      влево/вправо — листать,  подтвердить / назад — в меню";
        }

        // ------------------------------------------------------------------ devices
        void BuildDevices()
        {
            _devices = Screen("Devices");
            var c = new Vector2(0.5f, 0.5f);
            var panel = UIKit.Panel("P", _devices, c, new Vector2(0, -10), new Vector2(1500, 900));
            Label(panel, "УСТРОЙСТВА", 54, _display, Color.white, new Vector2(0.5f, 1f), new Vector2(0, -70), new Vector2(1380, 80), TextAlignmentOptions.Left, 10);
            _devicesText=Label(panel,"",32,_body,UIKit.Ink,c,new Vector2(-328,-24),new Vector2(720,634),TextAlignmentOptions.TopLeft);
            _devicesText.lineSpacing=7;
            var listRt=UIKit.Box("List",panel,c,new Vector2(363,2),new Vector2(658,510));
            _devicesList=listRt.gameObject.AddComponent<MenuList>();
            _devicesList.FontSize=33;
            _devicesList.RowHeight=94;
            _devicesList.Build(new[]{
                new MenuList.Item { label="Жилет   /   7 событий", confirm=()=>ShowScreen(_vest,_vestList) },
                new MenuList.Item { label="Тест платформы   /   4 наклона", confirm=()=>TestMotion(false) },
                new MenuList.Item { label="Жилет + платформа", confirm=()=>TestMotion(true) },
                new MenuList.Item { label="Центрировать VR", confirm=()=>_game.rig.Recenter() },
                new MenuList.Item { label="Назад", confirm=ShowMenu }
            },_body,_body);
            Label(panel,"F2    /    Телеметрия платформы и схема команд жилета",27,_body,UIKit.Accent,c,new Vector2(0,-374),new Vector2(1350,60),TextAlignmentOptions.Left);
        }

        void TestMotion(bool combined)
        {
            if (_testingMotion) return;
            if (combined) HapticsBridge.I.Play(HapticEvent.Collision);
            StartCoroutine(PlatformTest());
        }

        System.Collections.IEnumerator PlatformTest()
        {
            _testingMotion=true;
            var mp=MotionPlatform.I;
            var seq=new[]{Vector2.right,Vector2.left,Vector2.up,Vector2.down};
            foreach(var v in seq)
            {
                if(_activeScreen!=_devices) break;
                if(_game.Settings.motionOutput==MotionOutputMode.Futurift) mp.Impulse(v.x*6,v.y*6);
                float start=Time.unscaledTime;
                while(_activeScreen==_devices && Time.unscaledTime-start<1.9f)
                {
                    mp.TestTarget=Time.unscaledTime-start<1.05f ? v*9f : Vector2.zero;
                    yield return null;
                }
                mp.TestTarget=Vector2.zero;
            }
            _testingMotion=false;
        }

        string DevicesText()
        {
            var i=_input;
            var m=MotionPlatform.I;
            string wheel=i.WheelConnected ? $"Руль {i.WheelRaw*450:0}°    Газ {i.Throttle:P0}    Тормоз {i.Brake:P0}" : "Нет сигнала от руля";
            return $"<color=#FFB45D>LOGITECH G29</color>\n{wheel}\nКПП    {(i.ShifterUsed ? i.Gear.ToString() : "—")}\n\n"+
                $"<color=#FFB45D>ПЛАТФОРМА    {_game.Settings.motionIntensity:P0}</color>\n<size=85%>{m.OutputStatus}</size>\nТангаж {m.Pitch:0.0}°     Крен {m.Roll:0.0}°\n\n"+
                $"<color=#FFB45D>BHAPTICS</color>\n{HapticsBridge.I.Status}\n\n<color=#FFB45D>OPENXR</color>\n{XRRig.Status}";
        }

        void BuildVest()
        {
            _vest=Screen("Vest");
            var c=new Vector2(0.5f,0.5f);
            var panel=UIKit.Panel("P",_vest,c,Vector2.zero,new Vector2(1610,920));
            Label(panel,"ПРОВЕРКА ЖИЛЕТА",51,_display,Color.white,c,new Vector2(0,376),new Vector2(1480,90),TextAlignmentOptions.Left,5);
            var list=UIKit.Box("List",panel,c,new Vector2(-390,-34),new Vector2(710,694));
            _vestList=list.gameObject.AddComponent<MenuList>();
            _vestList.FontSize=34;
            _vestList.RowHeight=85;
            var rows=new List<MenuList.Item>();
            foreach(var cue in HapticEvent.All)
                rows.Add(new MenuList.Item{label=cue.name,confirm=()=>HapticsBridge.I.Play(cue.id)});
            rows.Add(new MenuList.Item{label="Назад",confirm=LeaveVest});
            _vestList.Build(rows,_body,_body);
            _vestTitle=Label(panel,"",40,_display,UIKit.Accent,c,new Vector2(380,235),new Vector2(665,92),TextAlignmentOptions.Left);
            _vestRule=Label(panel,"",36,_body,UIKit.Ink,c,new Vector2(380,53),new Vector2(665,244),TextAlignmentOptions.TopLeft);
            _vestResult=Label(panel,"",29,_body,UIKit.InkDim,c,new Vector2(380,-226),new Vector2(665,280),TextAlignmentOptions.TopLeft);
        }

        void LeaveVest()
        {
            HapticsBridge.I.StopAll();
            ShowScreen(_devices,_devicesList);
        }

        void RefreshVest()
        {
            var hp=HapticsBridge.I;
            int i=_vestList.Selected;
            var cue=i<HapticEvent.All.Length ? HapticEvent.All[i] : null;
            _vestTitle.text=cue?.id ?? "Устройства";
            _vestRule.text=cue==null ? "Вернуться к списку устройств." : cue.rule;
            _vestResult.text=$"{hp.Status}    /    {_game.Settings.vestPower:P0}    /    {(_game.Settings.localVest ? "Моторы" : "События")}\nПоследний вызов    {hp.LastEvent}\n{hp.Result}\n\n<color=#FFB45D>Enter  /  запустить выбранный эффект</color>";
        }

        public void PreviewScreen(int index)
        {
            if(!AutoTest.Enabled) return;
            if(index==1) ShowScreen(_settings,_settingsList);
            else if(index==2) ShowScreen(_devices,_devicesList);
            else if(index==3) ShowScreen(_vest,_vestList);
            else if(index==4) ShowScreen(_howto,null);
            else ShowMenu();
        }

        // ------------------------------------------------------------------ intro / clear / failure
        void BuildIntro()
        {
            _intro = Screen("Intro");
            var c = new Vector2(0.5f, 0.5f);
            var panel = UIKit.Panel("P", _intro, c, new Vector2(0, 120), new Vector2(1300, 560));
            _introSector = Label(panel, "", 30, _body, UIKit.Accent, new Vector2(0.5f, 1f), new Vector2(0, -60), new Vector2(1200, 50), TextAlignmentOptions.Center, 12);
            _introTitle = Label(panel, "", 110, _display, Color.white, new Vector2(0.5f, 1f), new Vector2(0, -160), new Vector2(1250, 140), TextAlignmentOptions.Center, 16);
            var strip = UIKit.Box("Strip", panel, new Vector2(0.5f, 1f), new Vector2(0, -245), new Vector2(700, 10));
            UIKit.SpectrumStrip(strip, 6f);
            _introRule = Label(panel, "", 34, _body, UIKit.Ink, c, new Vector2(0, -60), new Vector2(1180, 170), TextAlignmentOptions.Center);
            _introExample = Label(panel, "", 56, _display, Color.white, new Vector2(0.5f, 0f), new Vector2(0, 70), new Vector2(1180, 90), TextAlignmentOptions.Center);
        }

        void BuildClear()
        {
            _clear = Screen("Clear");
            var c = new Vector2(0.5f, 0.5f);
            var panel = UIKit.Panel("P", _clear, c, new Vector2(0, 100), new Vector2(1100, 500));
            _clearTitle = Label(panel, "СЕКТОР ПРОЙДЕН", 80, _display, Color.white, new Vector2(0.5f, 1f), new Vector2(0, -100), new Vector2(1050, 120), TextAlignmentOptions.Center, 12);
            _clearStats = Label(panel, "", 38, _body, UIKit.Ink, c, new Vector2(0, -60), new Vector2(1000, 260), TextAlignmentOptions.Center);
        }

        void BuildFailure()
        {
            _failure = Screen("Failure");
            var c = new Vector2(0.5f, 0.5f);
            var panel = UIKit.Panel("P", _failure, c, new Vector2(0, 100), new Vector2(1100, 420));
            panel.Find("Edge").GetComponent<Image>().color = new Color(1f, 0.3f, 0.25f, 0.8f);
            Label(panel, "СБОЙ ЦЕЛОСТНОСТИ", 76, _display, new Color(1f, 0.45f, 0.4f), new Vector2(0.5f, 1f), new Vector2(0, -110), new Vector2(1050, 120), TextAlignmentOptions.Center, 10);
            Label(panel, "Ядро разрушено. Сектор перезапускается\nс новой конфигурацией Врат.", 38, _body, UIKit.Ink, c, new Vector2(0, -60), new Vector2(1000, 160));
        }

        // ------------------------------------------------------------------ results
        void BuildResults()
        {
            _results = Screen("Results");
            var c = new Vector2(0.5f, 0.5f);
            var panel = UIKit.Panel("P", _results, c, new Vector2(0, 0), new Vector2(1640, 960));
            Label(panel, "ЗАБЕГ ЗАВЕРШЁН", 56, _display, Color.white, new Vector2(0.5f, 1f), new Vector2(0, -70), new Vector2(1500, 80), TextAlignmentOptions.Left, 12);
            var ring = UIKit.Box("GradeRing", panel, c, new Vector2(-560, 80), new Vector2(340, 340));
            UIKit.Image(ring, UIKit.Glow, new Color(0.5f, 0.8f, 1f, 0.25f), "G").rectTransform.offsetMin = new Vector2(-80, -80);
            ring.Find("G").GetComponent<Image>().rectTransform.offsetMax = new Vector2(80, 80);
            UIKit.Image(ring, UIKit.RingSprite, new Color(0.6f, 0.85f, 1f, 0.9f), "R");
            _resultsGrade = UIKit.Text(ring, "S", 190, _display, Color.white);
            _resultsScore = Label(panel, "", 92, _display, Color.white, c, new Vector2(-560, -160), new Vector2(500, 110));
            _resultsRank = Label(panel, "", 30, _body, UIKit.Accent, c, new Vector2(-560, -235), new Vector2(500, 50));
            _resultsStats = Label(panel, "", 34, _body, UIKit.Ink, c, new Vector2(170, 170), new Vector2(880, 300), TextAlignmentOptions.TopLeft);
            _resultsStats.lineSpacing = 10;
            _resultsTable = Label(panel, "", 28, _body, UIKit.Ink, c, new Vector2(170, -110), new Vector2(880, 260), TextAlignmentOptions.TopLeft);
            var listRt = UIKit.Box("List", panel, c, new Vector2(170, -370), new Vector2(880, 180));
            _resultsList = listRt.gameObject.AddComponent<MenuList>();
            _resultsList.FontSize = 34;
            _resultsList.RowHeight = 86;
            _resultsList.Build(new[]
            {
                new MenuList.Item { label = "НОВЫЙ ЗАБЕГ", confirm = () => { Hide(); _game.StartRun(); } },
                new MenuList.Item { label = "ГЛАВНОЕ МЕНЮ", confirm = () => _game.EnterMenu() },
            }, _display, _body);
        }

        // ------------------------------------------------------------------ pause
        void BuildPause()
        {
            _pause = Screen("Pause");
            var c = new Vector2(0.5f, 0.5f);
            var panel = UIKit.Panel("P", _pause, c, new Vector2(0, 40), new Vector2(820, 620));
            Label(panel, "ПАУЗА", 64, _display, Color.white, new Vector2(0.5f, 1f), new Vector2(0, -70), new Vector2(760, 90), TextAlignmentOptions.Center, 14);
            var listRt = UIKit.Rect("List", panel, Vector2.zero, Vector2.one, new Vector2(40, 40), new Vector2(-40, -140));
            _pauseList = listRt.gameObject.AddComponent<MenuList>();
            _pauseList.Build(new[]
            {
                new MenuList.Item { label = "ПРОДОЛЖИТЬ", confirm = () => _game.Resume() },
                new MenuList.Item { label = "РЕКАЛИБРОВКА VR", confirm = () => _game.rig.Recenter() },
                new MenuList.Item { label = "НАСТРОЙКИ", confirm = () => { _returnTo = _pause; ShowScreen(_settings, _settingsList); } },
                new MenuList.Item { label = "ГЛАВНОЕ МЕНЮ", confirm = () => _game.QuitToMenu() },
            }, _display, _body);
        }

        // ------------------------------------------------------------------ HUD
        void BuildHud()
        {
            var root = _hud.transform;
            var c = new Vector2(0.5f, 0.5f);
            // left: integrity
            var left = UIKit.Panel("Integrity", root, c, new Vector2(-560, 40), new Vector2(360, 170), 0.1f);
            Label(left, "ЦЕЛОСТНОСТЬ", 26, _body, UIKit.InkDim, new Vector2(0.5f, 1f), new Vector2(0, -30), new Vector2(320, 34), TextAlignmentOptions.Left, 6);
            _integrityRow = UIKit.Rect("Cells", left, new Vector2(0, 0), new Vector2(1, 1), new Vector2(24, 45), new Vector2(-24, -60));
            _hudSpeed = Label(left, "", 28, _body, UIKit.Ink, new Vector2(0.5f, 0f), new Vector2(0, 22), new Vector2(320, 30), TextAlignmentOptions.Left);

            // centre: next gate
            var mid = UIKit.Panel("Next", root, c, new Vector2(0, 40), new Vector2(620, 220), 0.2f);
            _hudProtocol = Label(mid, "", 28, _body, UIKit.Accent, new Vector2(0.5f, 1f), new Vector2(0, -30), new Vector2(560, 34), TextAlignmentOptions.Center, 8);
            _hudHint = Label(mid, "", 70, _display, Color.white, c, new Vector2(0, -2), new Vector2(580, 100), TextAlignmentOptions.Center);
            var distBg = UIKit.Box("Dist", mid, new Vector2(0.5f, 0f), new Vector2(0, 26), new Vector2(520, 8));
            UIKit.Image(distBg, UIKit.Bar, new Color(1, 1, 1, 0.12f));
            var fill = UIKit.Image(distBg, UIKit.Bar, UIKit.Accent, "Fill");
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.sprite = null;
            _hudDistanceFill = fill;

            // right: score / combo / resonance pips
            var right = UIKit.Panel("Score", root, c, new Vector2(560, 40), new Vector2(360, 170), 0.1f);
            _hudScore = Label(right, "0", 54, _display, Color.white, new Vector2(0.5f, 1f), new Vector2(0, -55), new Vector2(330, 70), TextAlignmentOptions.Right);
            _hudCombo = Label(right, "", 30, _body, UIKit.Accent, new Vector2(0.5f, 0f), new Vector2(0, 58), new Vector2(330, 34), TextAlignmentOptions.Right);
            var pips = UIKit.Rect("Pips", right, new Vector2(0, 0), new Vector2(1, 0), new Vector2(24, 18), new Vector2(-24, 34));
            for (int i = 0; i < RunState.ResonanceStreak; i++)
            {
                var p = UIKit.Rect("P" + i, pips, new Vector2(i / (float)RunState.ResonanceStreak, 0), new Vector2((i + 1) / (float)RunState.ResonanceStreak, 1),
                    new Vector2(4, 0), new Vector2(-4, 0));
                var img = p.gameObject.AddComponent<Image>();
                img.sprite = UIKit.Bar;
                img.type = Image.Type.Sliced;
                img.color = new Color(1, 1, 1, 0.15f);
                _streakPips.Add(img);
            }

            // bottom: spectrum gear strip
            var strip = UIKit.Box("Gear", root, new Vector2(0.5f, 0f), new Vector2(0, 30), new Vector2(980, 34));
            _gearCells = UIKit.SpectrumStrip(strip, 10f);
            for (int i = 0; i < 7; i++)
                Label(_gearCells[i].transform, (i + 1).ToString(), 22, _display, new Color(0, 0, 0, 0.75f), c, Vector2.zero, new Vector2(60, 34));

            // top: sector + tutorial
            var sectorBar=UIKit.Box("Sector",root,c,new Vector2(0,180),new Vector2(1050,46));
            UIKit.Image(sectorBar,UIKit.Rounded,UIKit.Glass);
            _hudSector=UIKit.Text(sectorBar,"",27,_body,UIKit.InkDim);
            var tut = UIKit.Box("Tutorial", _main.transform, new Vector2(0.5f, 0.5f), new Vector2(0, 330), new Vector2(1500, 90));
            var bg=UIKit.Image(tut,UIKit.Rounded,UIKit.Glass);
            _hudTutorial = UIKit.Text(tut, "", 44, _body, Color.white);
            _hudTutorial.fontStyle = FontStyles.Bold;
            _hudTutorial.transform.parent.gameObject.SetActive(false);
            var badge=UIKit.Box("Cue",root,c,new Vector2(0,-199),new Vector2(585,52));
            UIKit.Image(badge,UIKit.Rounded,UIKit.Glass);
            _cueBadge=UIKit.Text(badge,"",29,_body,UIKit.Accent);
            _toastRoot = UIKit.Box("Toasts", _main.transform, new Vector2(0.5f, 0.5f), new Vector2(0, -200), new Vector2(1200, 100));
        }

        void RebuildIntegrity(int max)
        {
            foreach (var cell in _integrityCells) Destroy(cell.gameObject);
            _integrityCells.Clear();
            for (int i = 0; i < max; i++)
            {
                var r = UIKit.Rect("I" + i, _integrityRow, new Vector2(i / (float)max, 0), new Vector2((i + 1) / (float)max, 1), new Vector2(5, 0), new Vector2(-5, 0));
                var img = r.gameObject.AddComponent<Image>();
                img.sprite = UIKit.Bar;
                img.type = Image.Type.Sliced;
                _integrityCells.Add(img);
            }
        }

        public void OnIntegrity(int value) { /* refreshed every frame in UpdateHud */ }

        void BuildConsole()
        {
            var root = _console.transform;
            var c = new Vector2(0.5f, 0.5f);
            var l = UIKit.Box("L", root, c, new Vector2(-400, 0), new Vector2(300, 220));
            _conLeft = UIKit.Text(l, "", 34, _display, UIKit.Accent);
            var m = UIKit.Box("M", root, c, new Vector2(0, 0), new Vector2(380, 220));
            _conGear = UIKit.Image(m, UIKit.Rounded, Color.white, "Gear");
            _conCenter = UIKit.Text(m, "", 120, _display, new Color(0, 0, 0, 0.8f));
            var r = UIKit.Box("R", root, c, new Vector2(400, 0), new Vector2(300, 220));
            _conRight = UIKit.Text(r, "", 34, _display, UIKit.Accent);
        }

        // ------------------------------------------------------------------ public API
        public void ShowMenu()
        {
            _returnTo = _menu;
            SetHudVisible(false);
            _records.text = RecordsText();
            ShowScreen(_menu, _menuList);
        }

        public void ShowIntro(SectorDefinition def, int index, int total, bool restart)
        {
            SetHudVisible(false);
            _introSector.text = restart ? $"ПОВТОР СЕКТОРА  {index + 1} / {total}" : $"СЕКТОР  {index + 1} / {total}";
            _introTitle.text = def.title;
            _introRule.text = def.ruleText;
            _introExample.text = ExampleFor(def.introduced);
            ShowScreen(_intro, null);
        }

        static string ExampleFor(GateProtocol p)
        {
            switch (p)
            {
                case GateProtocol.Blend: return $"{UIKit.Dot(1)} + {UIKit.Dot(5)}  =  {UIKit.Dot(3)}";
                case GateProtocol.Sequence: return $"{UIKit.Dot(1)} → {UIKit.Dot(3)} → {UIKit.Dot(5)} → {UIKit.Dot(7)}";
                case GateProtocol.Inversion: return $"<color=#{Spectrum.Hex(2)}>О</color>  →  {UIKit.Dot(6)}        ?  →  {UIKit.Dot(0)}";
                case GateProtocol.Echo: return "?  →  цвет прошлых Врат";
                case GateProtocol.Direct: return $"{UIKit.Dot(4)}  →  {UIKit.Dot(4)}";
                default: return $"{UIKit.Dot(1)} {UIKit.Dot(2)} {UIKit.Dot(3)} {UIKit.Dot(4)} {UIKit.Dot(5)} {UIKit.Dot(6)} {UIKit.Dot(7)}";
            }
        }

        public void SetCountdown(string text)
        {
            _countdown.text = text;
            _countdown.transform.localScale = Vector3.one * 1.25f;
            if (string.IsNullOrEmpty(text)) return;
            if (text.Length > 2) Hide();
        }

        public void ShowHud()
        {
            Hide();
            RebuildIntegrity(_game.Run.maxIntegrity);
            SetHudVisible(true);
        }

        public void ShowSectorClear(SectorStats s, int index, int total)
        {
            SetHudVisible(false);
            _clearTitle.text = index + 1 < total ? "СЕКТОР ПРОЙДЕН" : "ПРИЗМА ПРОЙДЕНА";
            _clearStats.text =
                $"Точность  <b>{s.Accuracy * 100:0}%</b>      Очки  <b>{s.score:N0}</b>\n" +
                $"Чистых проходов  <b>{s.clean}/{s.gates}</b>      Время  <b>{s.time:0} с</b>" +
                (index + 1 < total ? $"\n\n<color=#7FD8FF>Впереди: {GameManager.I.SectorIndexTitle(index + 1)}</color>" : "");
            ShowScreen(_clear, null);
        }

        public void ShowFailure()
        {
            SetHudVisible(false);
            ShowScreen(_failure, null);
        }

        public void ShowResults(RunState run, int rank)
        {
            SetHudVisible(false);
            _returnTo = _results;
            _resultsGrade.text = run.Grade;
            _resultsGrade.color = run.Grade == "S" ? new Color(1f, 0.9f, 0.5f) : Color.white;
            _resultsScore.text = run.score.ToString("N0");
            _resultsRank.text = rank == 1 ? "НОВЫЙ РЕКОРД!" : rank > 0 ? $"{rank}-е место в таблице" : "";
            _resultsStats.text =
                $"Точность  <b>{run.Accuracy * 100:0}%</b>\n" +
                $"Лучшая серия  <b>{run.bestStreak}</b>      Резонансов  <b>{run.resonances}</b>\n" +
                $"Средняя скорость  <b>{run.AverageSpeed * 3.6f:0} км/ч</b>\n" +
                $"Время в полёте  <b>{Mathf.FloorToInt(run.totalTime / 60)}:{Mathf.FloorToInt(run.totalTime % 60):00}</b>";
            var t = "<color=#BAC4D8>СЕКТОР<pos=340>ТОЧНОСТЬ<pos=540>ОЧКИ<pos=700>ПОВТОРЫ</color>\n";
            foreach (var s in run.sectors)
                t += $"{s.title}<pos=340>{s.Accuracy * 100:0}%<pos=540>{s.score:N0}<pos=700>{s.restarts}\n";
            _resultsTable.text = t;
            _resultsList.Select(0);
            ShowScreen(_results, _resultsList);
        }

        public void ShowPause()
        {
            SetHudVisible(false);
            _returnTo = _pause;
            _pauseList.Select(0);
            ShowScreen(_pause, _pauseList);
            _groups[_pause].alpha=1f;
        }

        public void HidePause()
        {
            Hide();
            if (_game.State == GameState.Playing) SetHudVisible(true);
        }

        public void Hide()
        {
            if (_activeScreen != null) _activeScreen.gameObject.SetActive(false);
            _activeScreen = null;
            _activeMenu = null;
        }

        void ShowScreen(RectTransform screen, MenuList menu)
        {
            if (_activeScreen==_devices) MotionPlatform.I.TestTarget=Vector2.zero;
            if (_activeScreen != null && _activeScreen != screen) _activeScreen.gameObject.SetActive(false);
            _screenAge=0;
            _activeScreen = screen;
            _activeMenu = menu;
            screen.gameObject.SetActive(true);
            _groups[screen].alpha = 0f;
            screen.anchoredPosition = new Vector2(0, -24);
            if (screen == _howto) { _howtoIndex = 0; RefreshHowTo(); }
        }

        void SetHudVisible(bool on, bool instant = false)
        {
            _hudVisible = on;
            _toastRoot.gameObject.SetActive(on);
            if (instant) _hudGroup.alpha = on ? 1 : 0;
            _console.gameObject.SetActive(true);
        }

        public void Toast(string text, Color color, bool big = false)
        {
            var box = UIKit.Box("Toast", _toastRoot, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1200, 100));
            var t = UIKit.Text(box, text, big ? 76 : 54, _display, color);
            t.characterSpacing = 6;
            _toasts.Add((t, 0f));
        }

        // ------------------------------------------------------------------ update
        void Update()
        {
            if (_game == null) return;
            float dt = Time.unscaledDeltaTime;

            // screen fade / slide
            if (_activeScreen != null)
            {
                var g = _groups[_activeScreen];
                g.alpha = Mathf.MoveTowards(g.alpha, 1f, dt * 4f);
                _activeScreen.anchoredPosition = Vector2.Lerp(_activeScreen.anchoredPosition, Vector2.zero, 1f - Mathf.Exp(-dt * 10f));
            }
            _hudGroup.alpha = Mathf.MoveTowards(_hudGroup.alpha, _hudVisible ? 1f : 0f, dt * 3f);
            _countdown.transform.localScale = Vector3.Lerp(_countdown.transform.localScale, Vector3.one, 1f - Mathf.Exp(-dt * 8f));

            HandleInput();
            if (_activeScreen == _devices) _devicesText.text = DevicesText();
            _screenAge+=dt;
            if (_activeScreen==_menu)
            {
                _deviceMini.text=MiniStatus();
                _orbit.localRotation=Quaternion.Euler(0,0,Time.unscaledTime*5f);
                _logo.characterSpacing=-3+8*Mathf.Exp(-_screenAge*6);
            }
            if (_activeScreen==_vest) RefreshVest();
            _footer.text = FooterText();
            _footer.transform.parent.gameObject.SetActive(_footer.text.Length>0);
            UpdateHud(dt);
            UpdateConsole();
            UpdateToasts(dt);
        }

        void HandleInput()
        {
            if (_input == null) return;
            if (_activeScreen == _howto)
            {
                if (_input.NavX != 0) { _howtoIndex = (_howtoIndex + _input.NavX + HowTitles.Length) % HowTitles.Length; RefreshHowTo(); AudioDirector.I.Ui(_a.uiMove); }
                if (_input.Confirm || _input.Back) { AudioDirector.I.Ui(_a.uiBack); ShowMenu(); }
                return;
            }
            if (_activeMenu != null)
            {
                _activeMenu.HandleInput(_input);
                if (_input.Back)
                {
                    AudioDirector.I.Ui(_a.uiBack);
                    if (_activeScreen == _settings) Back();
                    else if (_activeScreen == _devices) ShowMenu();
                    else if (_activeScreen == _vest) LeaveVest();
                    else if (_activeScreen == _pause) _game.Resume();
                }
            }
        }

        string MiniStatus()
        {
            string Ok(bool b) => b ? "<color=#66F9C0>+</color>" : "<color=#8892AB>–</color>";
            return $"{Ok(_input.WheelConnected)} G29      {Ok(MotionPlatform.I.Active)} 2-DOF      {Ok(HapticsBridge.I.VestAvailable)} ЖИЛЕТ      {Ok(XRRig.XRActive)} VR";
        }

        string FooterText()
        {
            if (_activeMenu==null && _activeScreen!=_howto) return "";
            switch (_input.Source)
            {
                case InputSource.Wheel: return "Крестовина    выбор      /      Enter-диск    открыть      /      Options    пауза";
                case InputSource.Gamepad: return "Стик    выбор      /      A    открыть      /      B    назад";
                default: return "Стрелки    выбор      /      Enter    открыть      /      Backspace    назад      /      F2    телеметрия";
            }
        }

        void UpdateHud(float dt)
        {
            var run = _game.Run;
            if (run == null || _hudGroup.alpha <= 0.001f)
            {
                _hudTutorial.text = "";
                _hudTutorial.transform.parent.gameObject.SetActive(false);
                return;
            }
            for (int i = 0; i < _integrityCells.Count; i++)
            {
                bool alive = i < run.integrity;
                var col = run.integrity <= 1 ? new Color(1f, 0.3f, 0.25f) : UIKit.Accent;
                float blink = run.integrity <= 1 ? 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 8f) : 1f;
                _integrityCells[i].color = alive ? col * blink : new Color(1, 1, 1, 0.1f);
            }
            _hudSpeed.text = $"<color=#8A93A6>СКОРОСТЬ</color>  {_game.rider.Speed * 3.6f:0} км/ч";
            _hudScore.text = run.score.ToString("N0");
            float combo = 1f + Mathf.Min(Mathf.Max(run.streak - 1, 0), 20) * 0.1f;
            _hudCombo.text = run.streak > 0 ? $"СЕРИЯ {run.streak}   ×{combo:0.0}" : "";
            int pip = run.streak % RunState.ResonanceStreak;
            for (int i = 0; i < _streakPips.Count; i++)
                _streakPips[i].color = i < pip ? Color.Lerp(UIKit.Accent, Color.white, i / 6f) : new Color(1, 1, 1, 0.12f);

            int gear = _game.Core.ColorIndex;
            for (int i = 0; i < _gearCells.Length; i++)
            {
                bool on = gear == i + 1;
                var col = Spectrum.Get(i + 1);
                _gearCells[i].color = on ? col * 1.3f : new Color(col.r, col.g, col.b, 0.28f);
                _gearCells[i].rectTransform.localScale = Vector3.Lerp(_gearCells[i].rectTransform.localScale, on ? new Vector3(1.08f, 1.6f, 1f) : Vector3.one, 1f - Mathf.Exp(-dt * 12f));
            }

            var spec = _game.gates.NextSpec;
            if (spec != null)
            {
                _hudProtocol.text = ProtocolName(spec.protocol);
                _hudHint.text = HintGlyphs(spec);
                float dist = spec.s - _game.Core.S;
                float span = Mathf.Max(30f, _game.rider.BaseSpeed * _game.CurrentSector.gateInterval);
                _hudDistanceFill.fillAmount = 1f - Mathf.Clamp01(dist / span);
                _hudDistanceFill.color = dist < 25f ? Color.white : UIKit.Accent;
            }
            else
            {
                _hudProtocol.text = "";
                _hudHint.text = "";
                _hudDistanceFill.fillAmount = 0;
            }
            var def = _game.CurrentSector;
            int done = run.Current != null ? run.Current.gates : 0;
            _hudSector.text = $"СЕКТОР {run.sectorIndex + 1} · {def.title}   ·   ВРАТА {Mathf.Min(done + 1, def.gateCount)}/{def.gateCount}" +
                              (_game.InTurbulence ? "   ·   <color=#FFB347>ТУРБУЛЕНТНОСТЬ</color>" : "");
            _hudTutorial.text = _game.TutorialText ?? "";
            _hudTutorial.transform.parent.gameObject.SetActive(_hudTutorial.text.Length>0);
            var hp=HapticsBridge.I;
            if (_lastCue!=hp.Sequence)
            {
                _lastCue=hp.Sequence;
                var cue=System.Array.Find(HapticEvent.All,x=>x.id==hp.LastEvent);
                _cueBadge.text="BHAPTICS    /    "+cue?.name;
            }
            _cueBadge.transform.parent.gameObject.SetActive(Time.unscaledTime-hp.LastEventTime<1.55f && _game.Settings.haptics && _game.Settings.vestPower>0);
        }

        static string ProtocolName(GateProtocol p)
        {
            switch (p)
            {
                case GateProtocol.Blend: return "СМЕШЕНИЕ · ЦВЕТ ПОСЕРЕДИНЕ";
                case GateProtocol.Sequence: return "РИТМ · СЛЕДУЮЩИЙ ШАГ";
                case GateProtocol.Inversion: return "ИНВЕРСИЯ · ПРОТИВОПОЛОЖНЫЙ";
                case GateProtocol.Echo: return "ЭХО · ЦВЕТ ПРОШЛЫХ ВРАТ";
                default: return "ПРЯМОЙ · ЭТОТ ЦВЕТ";
            }
        }

        static string HintGlyphs(GateSpec s)
        {
            switch (s.protocol)
            {
                case GateProtocol.Blend: return $"{UIKit.Dot(s.hint[0])} + {UIKit.Dot(s.hint[1])}";
                case GateProtocol.Sequence: return $"{UIKit.Dot(s.hint[0])}→{UIKit.Dot(s.hint[1])}→{UIKit.Dot(s.hint[2])}→?";
                case GateProtocol.Inversion: return $"<color=#{Spectrum.Hex(s.hint[0])}>О</color> → ?";
                case GateProtocol.Echo: return "?";
                default: return UIKit.Dot(s.target);
            }
        }

        void UpdateConsole()
        {
            var run = _game.Run;
            int gear = _game.Core.ColorIndex;
            _conGear.color = gear == 0 ? new Color(0.85f, 0.88f, 0.95f, 0.9f) : Spectrum.Get(gear);
            _conCenter.text = gear == 0 ? "N" : gear.ToString();
            _conLeft.text = $"{_game.rider.Speed * 3.6f:0}\n<size=50%>КМ/Ч</size>";
            _conRight.text = run != null ? $"{run.integrity}/{run.maxIntegrity}\n<size=50%>ЦЕЛОСТН.</size>" : "—\n<size=50%>ЦЕЛОСТН.</size>";
        }

        void UpdateToasts(float dt)
        {
            for (int i = _toasts.Count - 1; i >= 0; i--)
            {
                var (t, age) = _toasts[i];
                age += dt;
                var rt = (RectTransform)t.transform.parent;
                rt.anchoredPosition = new Vector2(0, age * 90f);
                var c = t.color;
                c.a = Mathf.Clamp01(1.4f - age);
                t.color = c;
                t.transform.localScale = Vector3.one * (1f + Mathf.Max(0, 0.25f - age));
                if (age > 1.4f)
                {
                    Destroy(rt.gameObject);
                    _toasts.RemoveAt(i);
                }
                else _toasts[i] = (t, age);
            }
        }
    }
}
