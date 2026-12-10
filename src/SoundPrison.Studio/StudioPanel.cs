using System.Runtime.InteropServices;
using Godot;
using SoundPrison.Audio;
using SoundPrison.Core;
using SoundPrison.Pipeline;
using Variant = SoundPrison.Core.Variant;

namespace SoundPrison.Studio;

public partial class StudioPanel : Control
{
    private static readonly Color Ink = new("#f0eafa");
    private static readonly Color Muted = new("#a99aba");
    private static readonly Color Accent = new("#ccb6ff");
    private readonly Dictionary<string, Button> navigation = [];
    private readonly Dictionary<string, Control> pages = [];
    private readonly Toolchain tools = Toolchain.Locate();
    private ScenePainter painter = null!;
    private Label status = null!, playbackTime = null!, overview = null!, audioDetails = null!;
    private Button play = null!;
    private HSlider timeline = null!;
    private SpinBox rings = null!, candidates = null!, length = null!, cutoff = null!, effects = null!, glow = null!,
        particles = null!, shake = null!, ringWidth = null!, opening = null!, closing = null!, jobs = null!,
        layers = null!, sourceOffset = null!, releaseAt = null!, releaseWave = null!;
    private LineEdit seed = null!, destination = null!, title = null!, author = null!, license = null!,
        sourceField = null!, beatFile = null!, hook = null!, musicSeed = null!;
    private OptionButton theme = null!, variant = null!, style = null!, format = null!, capture = null!,
        counter = null!, filter = null!, wall = null!, listening = null!;
    private CheckButton diagnostics = null!, strict = null!, monetization = null!, modification = null!;
    private SpinBox ball = null!, speed = null!, rotation = null!, aperture = null!, spacing = null!,
        restitution = null!, friction = null!, gravity = null!, gravityDirection = null!;
    private LineEdit attribution = null!, restrictions = null!;
    private SpinBox zoom = null!, trail = null!, musicMotion = null!;
    private OptionButton typeface = null!;
    private VBoxContainer library = null!;
    private WaveStrip wave = null!;
    private TextEdit beatEditor = null!;
    private AudioStreamPlayer monitor = null!;
    private Replay? replay;
    private MusicTrack? song;
    private float[]? bassEnvelope;
    private AudioStreamWav? clean, muffled, mixed;
    private CancellationTokenSource? activeJob;
    private ProductionRequest? pausedRequest;
    private double time;
    private bool playing;
    private readonly Vector2I previewSize = new(420, 746);

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Theme = BuildTheme();
        var content = new MarginContainer();
        AddChild(content);
        content.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        SetMargins(content, 28);
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 20);
        content.AddChild(body);

        var sidebar = Box(body, 205);
        sidebar.AddChild(LabelText("SOUND PRISON", 25, Ink));
        sidebar.AddChild(LabelText("STUDIO", 15, Accent));
        sidebar.AddChild(new HSeparator());
        foreach (var name in new[] { "Tableau de bord", "Création", "Audio", "Graphismes", "Lots", "Bibliothèque" })
        {
            var button = new Button { Text = name, Alignment = HorizontalAlignment.Left, CustomMinimumSize = new(0, 40), ToggleMode = true };
            button.Pressed += () => SelectPage(name);
            navigation[name] = button;
            sidebar.AddChild(button);
        }
        sidebar.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        sidebar.AddChild(LabelText("Atelier local · Windows", 13, Muted));

        var middle = Box(body, 430);
        middle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var aspect = new AspectRatioContainer { Ratio = 9f / 16, StretchMode = AspectRatioContainer.StretchModeEnum.Fit,
            SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new(310, 500) };
        middle.AddChild(aspect);
        var screen = new SubViewportContainer { Stretch = true, MouseFilter = MouseFilterEnum.Ignore };
        aspect.AddChild(screen);
        var canvas = new SubViewport { Size = previewSize, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Disable3D = true };
        screen.AddChild(canvas);
        painter = new ScenePainter();
        canvas.AddChild(painter);
        canvas.SizeChanged += () => UpdateVisual();
        var player = new HBoxContainer();
        middle.AddChild(player);
        play = Action(player, "Lire", TogglePlayback);
        timeline = new HSlider { MinValue = 0, MaxValue = 65, Step = 1.0 / 60, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        player.AddChild(timeline);
        timeline.ValueChanged += value => { time = value; ShowTime(); if (monitor.Playing) monitor.Seek((float)time); };
        playbackTime = LabelText("00:00 / 01:05", 14, Muted);
        player.AddChild(playbackTime);
        status = LabelText("Prêt.", 15, Accent);
        status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        status.CustomMinimumSize = new(320, 36);
        middle.AddChild(status);

        var inspector = Box(body, 350);
        foreach (var name in navigation.Keys)
        {
            var panel = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, Visible = false };
            inspector.AddChild(panel);
            var page = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            page.AddThemeConstantOverride("separation", 10);
            panel.AddChild(page);
            page.AddChild(LabelText(name, 27, Ink));
            pages[name] = panel;
            switch (name)
            {
                case "Tableau de bord": Dashboard(page); break;
                case "Création": Creation(page); break;
                case "Audio": AudioPage(page); break;
                case "Graphismes": VisualPage(page); break;
                case "Lots": BatchPage(page); break;
                case "Bibliothèque":
                    Action(page, "Actualiser", Refresh);
                    library = Box(page);
                    break;
            }
        }
        monitor = new AudioStreamPlayer();
        AddChild(monitor);
        SelectPage("Création");
        TryLoadDemo();
        Refresh();
    }

    private void Dashboard(VBoxContainer page)
    {
        overview = LabelText("", 17, Muted);
        overview.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        page.AddChild(overview);
        Action(page, "Ouvrir les exports", () => { Directory.CreateDirectory(OutputRoot()); OS.ShellOpen(OutputRoot()); });
    }

    private void Creation(VBoxContainer page)
    {
        seed = Edit(page, "Seed de recherche", "1");
        rings = Number(page, "Anneaux", 1, 5000, 24);
        variant = Choice(page, "Variante", ["Classique", "Rotation alternée", "Résistance variable", "Réaction en chaîne",
            "Résonance musicale", "Ouverture mobile", "Double ouverture", "Prison à bandes", "Caverne", "Sol"], (int)Variant.Cavern);
        layers = Number(page, "Couches visuelles", 6, 105000, 5000);
        length = Number(page, "Durée (s)", 5, 120, 14);
        candidates = Number(page, "Candidats", 1, 10000, 10000);
        variant.ItemSelected += index =>
        {
            bool cavern = index == (int)Variant.Cavern;
            candidates.MaxValue = index == (int)Variant.Bands ? 1000 : 10000;
            candidates.Value = cavern ? 10000 : 1000;
            if (index == (int)Variant.Sol)
            {
                length.Value = 61;
                rings.Value = 60;
                candidates.Value = 6000;
            }
            opening.Value = cavern ? 120 : 60;
            closing.Value = cavern ? 350 : 240;
        };
        strict = Switch(page, "Fenêtres de progression du preset", true);
        format = Choice(page, "Profil vidéo", ["1080 × 1920 · 60 FPS", "720 × 1280 · 60 FPS", "540 × 960 · 30 FPS"], 0);
        diagnostics = Switch(page, "Afficher les diagnostics et la zone utile", false);
        diagnostics.Toggled += _ => UpdateVisual();
        Action(page, "Chercher et prévisualiser", () => Preview(true));
        Action(page, "Exporter une vidéo", () => StartJob(1));
        Action(page, "Exporter le rejeu affiché", ExportPreview);
        var expanded = Switch(page, "Paramètres physiques avancés", false);
        var advanced = Box(page);
        advanced.Visible = false;
        expanded.Toggled += show => advanced.Visible = show;
        ball = Number(advanced, "Rayon de la bille", 1, 9, 3.2, .1);
        speed = Number(advanced, "Facteur de vitesse", 0.25, 3, 1, .05);
        rotation = Number(advanced, "Facteur de rotation", 0, 3, 1, .05);
        aperture = Number(advanced, "Facteur d’ouverture", 0.4, 2, 1, .05);
        spacing = Number(advanced, "Facteur d’espacement", 0.6, 3, 1, .05);
        restitution = Number(advanced, "Restitution", 0, 1, .995, .005);
        friction = Number(advanced, "Frottement", 0, 1, .004, .001);
        gravity = Number(advanced, "Gravité", 0, 150, 0, 5);
        gravityDirection = Number(advanced, "Direction de la gravité (°)", 0, 360, 90, 1);
    }

    private void AudioPage(VBoxContainer page)
    {
        style = Choice(page, "Style local", ["Melodic house", "Phonk mélodique", "Synthwave", "Ambient électronique",
            "Dream pop instrumentale", "Liquid drum and bass"], 0);
        musicSeed = Edit(page, "Seed musicale", "63");
        sourceField = Edit(page, "Chemin audio importé");
        sourceOffset = Number(page, "Début de l’extrait importé (s)", 0, 86400, 0, 0.01);
        releaseAt = Number(page, "Refrain dans l’extrait (s, 0 pour auto)", 0, 120, 0, 0.01);
        var dialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem,
            Title = "Importer une piste", Filters = ["*.wav,*.flac,*.mp3,*.aac,*.m4a ; Audio"] };
        AddChild(dialog);
        dialog.FileSelected += path => sourceField.Text = path;
        Action(page, "Choisir un fichier audio", () => dialog.PopupCenteredRatio(0.65f));
        title = Edit(page, "Titre");
        author = Edit(page, "Auteur");
        license = Edit(page, "Licence / autorisation");
        attribution = Edit(page, "Attribution");
        restrictions = Edit(page, "Restrictions de diffusion");
        monetization = Switch(page, "Monétisation autorisée", false);
        modification = Switch(page, "Modification autorisée", false);
        beatFile = Edit(page, "Carte de beats éditée (JSON, facultatif)");
        beatEditor = new TextEdit { CustomMinimumSize = new(0, 110), PlaceholderText = "Repères JSON du morceau" };
        page.AddChild(beatEditor);
        Action(page, "Enregistrer les repères édités", () =>
        {
            try
            {
                var events = System.Text.Json.JsonSerializer.Deserialize<MusicalMark[]>(beatEditor.Text, StudioJson.Options)
                    ?? throw new InvalidDataException("Aucun repère musical.");
                if (events.Any(mark => !double.IsFinite(mark.Time) || mark.Time < 0 || mark.Strength < 1))
                    throw new InvalidDataException("Les instants et les forces des repères sont invalides.");
                string path = Path.Combine(OutputRoot(), "work", "preview", "manual-beats.json");
                StudioJson.Write(path, events.OrderBy(mark => mark.Time).ToArray());
                beatFile.Text = path;
                status.Text = "Repères enregistrés. Relancez la prévisualisation pour les appliquer.";
            }
            catch (Exception error) { status.Text = error.Message; }
        });
        filter = Choice(page, "Traitement", ["Passe-bas", "High shelf"], 0);
        cutoff = Number(page, "Coupure (Hz)", 400, 4500, 1200, 50);
        wall = Choice(page, "Intensité du mur", ["Léger", "Marqué", "Profond"], 1);
        opening = Number(page, "Ouverture (ms)", 5, 1000, 120, 5);
        closing = Number(page, "Retour au mur (ms)", 5, 2000, 350, 5);
        effects = Number(page, "Effets sonores", 0, 1.5, 0.66, 0.05);
        Action(page, "Calculer l’aperçu audio", () => Preview(false));
        listening = Choice(page, "Écoute", ["Mix de scène", "Original", "Enfermé"], 0);
        listening.ItemSelected += _ => { if (playing) PlaySound(); };
        wave = new WaveStrip { CustomMinimumSize = new(0, 72) };
        page.AddChild(wave);
        audioDetails = LabelText("", 14, Muted);
        audioDetails.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        page.AddChild(audioDetails);
    }

    private void VisualPage(VBoxContainer page)
    {
        theme = Choice(page, "Palette", ["Violet nuit", "Bleu nuit", "Émeraude", "Obsidienne", "Rotation en lot"], 0);
        glow = Number(page, "Halo", 0, 1.5, 0.8, 0.05);
        particles = Number(page, "Particules", 0, 1.5, 0.8, 0.05);
        releaseWave = Number(page, "Onde de libération", 0, 1.5, 0.86, 0.05);
        shake = Number(page, "Vibration", 0, 1.5, 0.35, 0.05);
        ringWidth = Number(page, "Épaisseur visuelle", 0.6, 1.4, 1, 0.05);
        zoom = Number(page, "Zoom de caméra", 0.8, 1.13, 1, 0.01);
        trail = Number(page, "Longueur de la traînée", 0, 1.6, 1, 0.05);
        musicMotion = Number(page, "Réaction du fond à la musique", 0, 1.5, 1, 0.05);
        typeface = Choice(page, "Police du compteur", ["Bahnschrift", "Segoe UI", "Arial"], 0);
        hook = Edit(page, "Accroche facultative");
        counter = Choice(page, "Compteur", ["Nombre", "Nombre et progression", "Sans texte"], 0);
        foreach (var slider in new[] { glow, particles, releaseWave, shake, ringWidth, zoom, trail, musicMotion })
            slider.ValueChanged += _ => UpdateVisual();
        theme.ItemSelected += _ => UpdateVisual();
        counter.ItemSelected += _ => UpdateVisual();
        hook.TextChanged += _ => UpdateVisual();
        typeface.ItemSelected += _ => UpdateVisual();
    }

    private void BatchPage(VBoxContainer page)
    {
        jobs = Number(page, "Vidéos", 1, 100, 10);
        destination = Edit(page, "Dossier de sortie (facultatif)");
        capture = Choice(page, "Capture", ["Flux direct", "Séquence PNG"], 0);
        Action(page, "Démarrer le lot", () => StartJob((int)jobs.Value));
        Action(page, "Mettre en pause", () => activeJob?.Cancel());
        Action(page, "Reprendre le travail", () =>
        {
            if (pausedRequest is { } config)
                RunJob(config);
            else if (!string.IsNullOrWhiteSpace(destination.Text) &&
                     File.Exists(Path.Combine(destination.Text, "job.json")))
            {
                try { RunJob(StudioJson.Read<ProductionRequest>(Path.Combine(destination.Text, "job.json"))); }
                catch (Exception error) { status.Text = error.Message; }
            }
        });
        Action(page, "Abandonner la reprise", () => { activeJob?.Cancel(); pausedRequest = null; });
    }

    private static VBoxContainer Box(Node parent, float min = 0)
    {
        var box = new VBoxContainer { CustomMinimumSize = new(min, 0), SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 11);
        parent.AddChild(box);
        return box;
    }

    private static void SetMargins(MarginContainer node, int size)
    {
        foreach (var edge in new[] { "left", "right", "top", "bottom" })
            node.AddThemeConstantOverride("margin_" + edge, size);
    }

    private static Label LabelText(string text, int size, Color color)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    private static Button Action(Node parent, string label, Action callback)
    {
        var button = new Button { Text = label, CustomMinimumSize = new(0, 39) };
        parent.AddChild(button);
        button.Pressed += callback;
        return button;
    }

    private static LineEdit Edit(Node page, string label, string value = "")
    {
        page.AddChild(LabelText(label, 14, Muted));
        var control = new LineEdit { Text = value, CustomMinimumSize = new(0, 36) };
        page.AddChild(control);
        return control;
    }

    private static SpinBox Number(Node page, string label, double min, double max, double value, double step = 1)
    {
        page.AddChild(LabelText(label, 14, Muted));
        var control = new SpinBox { MinValue = min, MaxValue = max, Value = value, Step = step };
        page.AddChild(control);
        return control;
    }

    private static OptionButton Choice(Node page, string label, string[] items, int selected)
    {
        page.AddChild(LabelText(label, 14, Muted));
        var control = new OptionButton { CustomMinimumSize = new(0, 36) };
        foreach (var item in items) control.AddItem(item);
        control.Select(selected);
        page.AddChild(control);
        return control;
    }

    private static CheckButton Switch(Node page, string label, bool value)
    {
        var control = new CheckButton { Text = label, ButtonPressed = value };
        page.AddChild(control);
        return control;
    }

    private static Theme BuildTheme()
    {
        var result = new Theme { DefaultFontSize = 16, DefaultFont = new SystemFont
        { FontNames = ["Segoe UI", "Arial"], FontWeight = 400 } };
        foreach (var type in new[] { "Button", "OptionButton", "LineEdit" })
        {
            result.SetColor("font_color", type, Ink);
            result.SetColor("font_hover_color", type, Colors.White);
            result.SetColor("font_pressed_color", type, Accent);
            result.SetStylebox("normal", type, BoxStyle(new("#211a31"), new("#3a304a")));
            result.SetStylebox("hover", type, BoxStyle(new("#2e2345"), new("#675285")));
            result.SetStylebox("pressed", type, BoxStyle(new("#3a2856"), new("#9d71e2")));
            result.SetStylebox("focus", type, BoxStyle(new(0, 0, 0, 0), new("#9569d9")));
        }
        return result;
    }

    private static StyleBoxFlat BoxStyle(Color color, Color border)
    {
        var styleBox = new StyleBoxFlat { BgColor = color, BorderColor = border, ContentMarginLeft = 12,
            ContentMarginRight = 12, ContentMarginTop = 8, ContentMarginBottom = 8 };
        styleBox.SetBorderWidthAll(1);
        styleBox.SetCornerRadiusAll(8);
        return styleBox;
    }

    private void SelectPage(string name)
    {
        foreach (var item in pages) item.Value.Visible = item.Key == name;
        foreach (var item in navigation) item.Value.SetPressedNoSignal(item.Key == name);
        if (name is "Tableau de bord" or "Bibliothèque") Refresh();
    }

    private string OutputRoot() => Path.Combine(tools.Root, "outputs");

    private ProductionRequest Current(int count, string output)
    {
        int width = new[] { 1080, 720, 540 }[format.Selected];
        int height = width * 16 / 9;
        var audio = new AudioSettings(cutoff.Value, 0.20, opening.Value / 1000, closing.Value / 1000,
            effects.Value, (FilterMode)filter.Selected, (WallProfile)wall.Selected);
        var force = Vec.Polar(gravity.Value, gravityDirection.Value * Math.PI / 180);
        var tuning = new PhysicsSettings(ball.Value, speed.Value, rotation.Value, aperture.Value, spacing.Value,
            restitution.Value, friction.Value, force.X, force.Y);
        var search = new SearchOptions(ulong.Parse(seed.Text), (int)candidates.Value, (int)rings.Value, length.Value,
            (SoundPrison.Core.Variant)variant.Selected, 4, 3, strict.ButtonPressed, tuning, strict.ButtonPressed,
            Layers: (int)layers.Value, ReleaseAt: variant.Selected == (int)Variant.Cavern && releaseAt.Value > 0 ? releaseAt.Value : null);
        var video = new VideoSettings(width, height, format.Selected == 2 ? 30 : 60,
            Capture: capture.Selected == 1 ? "png" : "pipe");
        string? source = Present(sourceField);
        var rights = source is null ? null : new MusicRights(Present(title) ?? Path.GetFileNameWithoutExtension(source),
            Present(author) ?? "Inconnu", source, Present(license) ?? "Unknown", monetization.ButtonPressed,
            modification.ButtonPressed, Present(attribution), Present(restrictions));
        return new(output, search, video, Visual(), audio, ulong.Parse(musicSeed.Text), (Style)style.Selected, source,
            rights, SourceOffset: sourceOffset.Value, ManualBeats: Present(beatFile), Count: count);
    }

    private static string? Present(LineEdit field) => string.IsNullOrWhiteSpace(field.Text) ? null : field.Text;

    private VisualSettings Visual() => new(new[] { "violet", "night", "emerald", "obsidian", "rotate" }[theme.Selected],
        glow.Value, particles.Value, shake.Value, ringWidth.Value, new[] { "count", "progress", "none" }[counter.Selected],
        hook.Text, diagnostics.ButtonPressed, zoom.Value, trail.Value, musicMotion.Value, typeface.GetItemText(typeface.Selected),
        releaseWave.Value);

    private void UpdateVisual()
    {
        if (theme is null || counter is null || painter.GetParent() is not SubViewport canvas)
            return;
        var region = canvas.Size;
        if (region.X > 10 && region.Y > 10)
            painter.Configure(replay, region, Visual(), diagnostics.ButtonPressed, bassEnvelope);
    }

    private void TryLoadDemo()
    {
        string preferred = Path.Combine(OutputRoot(), "caverne-casse-finale", "sound-prison.replay.json");
        if (!File.Exists(preferred)) preferred = Path.Combine(OutputRoot(), "caverne-casse", "sound-prison.replay.json");
        if (!File.Exists(preferred)) preferred = Path.Combine(OutputRoot(), "prototype-caverne-final", "sound-prison.replay.json");
        if (!File.Exists(preferred)) preferred = Path.Combine(OutputRoot(), "prototype-caverne", "sound-prison.replay.json");
        if (!File.Exists(preferred)) preferred = Path.Combine(OutputRoot(), "prison-bandes-finale", "sound-prison.replay.json");
        if (!File.Exists(preferred)) preferred = Path.Combine(OutputRoot(), "prison-bandes", "sound-prison.replay.json");
        if (!File.Exists(preferred)) preferred = Path.Combine(OutputRoot(), "violet-release", "sound-prison.replay.json");
        var path = File.Exists(preferred) ? preferred : Path.Combine(OutputRoot(), "demo", "sound-prison.replay.json");
        string master = Path.Combine(Path.GetDirectoryName(path)!, "sound-prison.wav");
        string original = Path.Combine(Path.GetDirectoryName(path)!, "ecoutes", "original.wav");
        if (!File.Exists(path))
        {
            string preset = File.Exists(Path.Combine(tools.Root, "presets", "cavern-preview.replay.json"))
                ? "cavern-preview" : "bands-preview";
            path = Path.Combine(tools.Root, "presets", preset + ".replay.json");
            master = Path.Combine(tools.Root, "presets", preset + ".wav");
            original = Path.Combine(tools.Root, "presets", preset + "-original.wav");
        }
        try
        {
            if (File.Exists(path))
            {
                replay = StudioJson.Read<Replay>(path);
                status.Text = "Démo chargée depuis la bibliothèque.";
                if (File.Exists(master))
                {
                    var pcm = Music.ReadFloatWav(master);
                    mixed = Pcm(pcm);
                    bassEnvelope = BeatAnalysis.Analyze(pcm).Bass;
                }
                if (replay.Spec.Variant == Variant.Cavern && File.Exists(original))
                {
                    var source = Music.ReadFloatWav(original);
                    clean = Pcm(source);
                    muffled = Pcm(Mixer.RenderEnclosed(replay, source, new()));
                    var analysis = BeatAnalysis.Analyze(source);
                    wave.Samples = analysis.Waveform;
                    wave.Beats = replay.Spec.Music;
                    bassEnvelope = analysis.Bass;
                    wave.QueueRedraw();
                }
            }
            else
                replay = Physics.Run(Search.Generate(new(Duration: 14, Variant: Variant.Cavern), 42, []));
            timeline.MaxValue = replay.Spec.Duration;
            UpdateVisual();
            ShowTime();
        }
        catch (Exception) { status.Text = "Cherchez une simulation pour commencer."; }
    }

    private async void Preview(bool search)
    {
        if (activeJob is not null) return;
        try
        {
            var work = Path.Combine(OutputRoot(), "work", "preview");
            Directory.CreateDirectory(work);
            var input = Current(1, work);
            if (!search && replay is { } current)
                input = input with { Search = input.Search with { Duration = current.Spec.Duration } };
            activeJob = new();
            var token = activeJob.Token;
            var previous = replay;
            double playhead = search ? 0 : time;
            bool resume = !search && playing;
            playing = false;
            monitor.Stop();
            status.Text = search ? "Recherche des trajectoires et préparation audio…" : "Préparation audio…";
            var result = await Task.Run(async () =>
            {
                var music = await new Production(tools).GetMusicAsync(input, work, token);
                var selected = previous;
                if (search || selected is null)
                {
                    var report = Production.FindCandidates(input.Search, music.Marks, work, token);
                    if (report.Selected.FirstOrDefault() is not { } best)
                        throw new InvalidOperationException("Aucune simulation conforme. Essayez davantage de candidats ou ajustez le preset.");
                    selected = Physics.Run(best.Spec, true, token);
                }
                var pcm = Mixer.Render(selected, music.Stereo, input.Audio, token);
                var enclosed = Mixer.RenderEnclosed(selected, music.Stereo, input.Audio, token);
                return (music, selected, pcm, enclosed, analysis: BeatAnalysis.Analyze(music.Stereo));
            }, token);
            song = result.music;
            replay = result.selected;
            clean = Pcm(song.Stereo);
            mixed = Pcm(result.pcm);
            muffled = Pcm(result.enclosed);
            bassEnvelope = result.analysis.Bass;
            wave.Samples = result.analysis.Waveform;
            wave.Beats = song.Marks;
            wave.Transitions = replay.Events.Where(item => item.Kind is EventKind.BandExit or EventKind.BandCleared or
                EventKind.CavernPass or EventKind.CavernReturn or EventKind.CavernBlocked or EventKind.FinalEscape).ToArray();
            wave.QueueRedraw();
            beatEditor.Text = System.Text.Json.JsonSerializer.Serialize(song.Marks,
                new System.Text.Json.JsonSerializerOptions(StudioJson.Options) { WriteIndented = true });
            audioDetails.Text = $"{song.Rights.Title}   ·   {song.Bpm:0.#} BPM   ·   {song.Marks.Length} repères\n{song.Rights.License}";
            time = Math.Clamp(playhead, 0, replay.Spec.Duration);
            timeline.MaxValue = replay.Spec.Duration;
            timeline.SetValueNoSignal(time);
            int crossings = replay.Events.Count(item => item.Kind is EventKind.Crossing or EventKind.BandCleared or EventKind.CavernPass ||
                replay.Spec.Variant == Variant.Sol && item.Kind == EventKind.FinalEscape);
            status.Text = $"Seed {replay.Spec.Seed} · {crossings} franchissements";
            UpdateVisual();
            playing = resume && time < replay.Spec.Duration;
            if (playing) PlaySound();
            ShowTime();
        }
        catch (Exception error) { status.Text = error.Message; }
        finally { activeJob?.Dispose(); activeJob = null; }
    }

    private static AudioStreamWav Pcm(float[] source)
    {
        var samples = new short[source.Length];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (short)(Math.Clamp(source[i], -1, 1) * 32767);
        return new AudioStreamWav { Stereo = true, MixRate = Music.SampleRate,
            Format = AudioStreamWav.FormatEnum.Format16Bits, Data = MemoryMarshal.AsBytes(samples.AsSpan()).ToArray() };
    }

    private void TogglePlayback()
    {
        if (replay is null) { Preview(true); return; }
        if (playing)
        {
            monitor.Stop();
            playing = false;
        }
        else
        {
            if (time >= replay.Spec.Duration) time = 0;
            playing = true;
            PlaySound();
        }
        ShowTime();
    }

    private void PlaySound()
    {
        monitor.Stop();
        monitor.Stream = (listening.Selected switch { 1 => clean, 2 => muffled, _ => mixed }) ?? mixed;
        if (monitor.Stream is not null)
            monitor.Play((float)time);
    }

    public override void _Process(double delta)
    {
        if (!playing || replay is null)
            return;
        time = Math.Min(replay.Spec.Duration, time + delta);
        if (time >= replay.Spec.Duration)
        {
            playing = false;
            monitor.Stop();
        }
        timeline.SetValueNoSignal(time);
        ShowTime();
    }

    private void ShowTime()
    {
        painter.At(time);
        playbackTime.Text = $"{TimeSpan.FromSeconds(time):mm\\:ss} / {TimeSpan.FromSeconds(timeline.MaxValue):mm\\:ss}";
        play.Text = playing ? "Pause" : "Lire";
    }

    private void StartJob(int count)
    {
        try
        {
            string path = Present(destination) ?? Path.Combine(OutputRoot(), DateTime.Now.ToString("yyyyMMdd-HHmmssfff"));
            RunJob(Current(count, path));
        }
        catch (Exception error) { status.Text = error.Message; }
    }

    private void ExportPreview()
    {
        if (replay is null || activeJob is not null) return;
        try
        {
            string path = Present(destination) ?? Path.Combine(OutputRoot(), DateTime.Now.ToString("yyyyMMdd-HHmmssfff"));
            string replayPath = Path.Combine(OutputRoot(), "work", "preview", "saved-" + Guid.NewGuid().ToString("N") + ".json");
            StudioJson.Write(replayPath, replay);
            var input = Current(1, path);
            RunJob(input with { Replay = replayPath,
                Search = input.Search with { Duration = replay.Spec.Duration, Variant = replay.Spec.Variant } });
        }
        catch (Exception error) { status.Text = error.Message; }
    }

    private async void RunJob(ProductionRequest input)
    {
        if (activeJob is not null) return;
        activeJob = new();
        pausedRequest = input;
        var token = activeJob.Token;
        try
        {
            var progress = new Progress<JobProgress>(item =>
                status.Text = $"{item.Index}/{item.Total} · {item.Stage}\n{item.Detail}");
            var result = await Task.Run(() => new Production(tools).RunAsync(input, progress, token), token);
            status.Text = $"{result.Length} / {input.Count} export(s) validé(s).";
            pausedRequest = null;
            Refresh();
        }
        catch (OperationCanceledException) { status.Text = "Travail arrêté. Les étapes validées sont conservées."; }
        catch (Exception error) { status.Text = error.Message; }
        finally { activeJob.Dispose(); activeJob = null; }
    }

    private void Refresh()
    {
        if (library is null || overview is null)
            return;
        foreach (var child in library.GetChildren())
        {
            library.RemoveChild(child);
            child.QueueFree();
        }
        Directory.CreateDirectory(OutputRoot());
        var manifests = new List<ExportManifest>();
        foreach (var path in Directory.EnumerateFiles(OutputRoot(), "sound-prison*.json", SearchOption.AllDirectories)
            .Where(path => !path.EndsWith(".replay.json") && !path.EndsWith(".failure.json")))
        {
            try
            {
                var item = StudioJson.Read<ExportManifest>(path);
                if (File.Exists(item.Video))
                    manifests.Add(item);
            }
            catch (Exception) { /* Another job can be finalizing this manifest. */ }
        }
        var drive = new DriveInfo(Path.GetPathRoot(OutputRoot())!);
        overview.Text = $"{manifests.Count} exports validés\n{drive.AvailableFreeSpace / Math.Pow(1024, 3):0} Gio disponibles"
            + (manifests.Count > 0 ? $"\nRendu observé : {manifests.Average(m => m.RenderSeconds):0.0} s en moyenne" : "");
        foreach (var item in manifests.OrderByDescending(x => x.Created))
        {
            if (item.Captures.FirstOrDefault(File.Exists) is { } imageFile && Image.LoadFromFile(imageFile) is { } still)
            {
                still.Resize(72, 128, Image.Interpolation.Lanczos);
                library.AddChild(new TextureRect { Texture = ImageTexture.CreateFromImage(still),
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered });
                still.Dispose();
            }
            string score = item.Score is { } rated ? $" · {rated.Total:0.#}/100" : "";
            var label = LabelText($"{item.Music.Title} · {item.Validation.VideoSeconds:0.#} s{score}\n{item.Visual.Theme} · seed {item.Seed}\n{item.Created:dd/MM/yyyy} · validé",
                14, Muted);
            library.AddChild(label);
            Action(library, "Ouvrir la vidéo", () => OS.ShellOpen(item.Video));
            Action(library, "Charger le rejeu", () =>
            {
                replay = StudioJson.Read<Replay>(item.Replay);
                timeline.MaxValue = replay.Spec.Duration;
                time = 0;
                clean = null;
                muffled = null;
                var pcm = File.Exists(item.Master) ? Music.ReadFloatWav(item.Master) : null;
                mixed = pcm is null ? null : Pcm(pcm);
                bassEnvelope = pcm is null ? null : BeatAnalysis.Analyze(pcm).Bass;
                UpdateVisual();
                ShowTime();
            });
        }
    }
}

public partial class WaveStrip : Control
{
    public float[] Samples { get; set; } = [];
    public MusicalMark[] Beats { get; set; } = [];
    public SimulationEvent[] Transitions { get; set; } = [];

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), new Color("#161023"));
        if (Samples.Length == 0) return;
        for (int x = 0; x < (int)Size.X; x++)
        {
            int index = Math.Clamp((int)(x / Size.X * Samples.Length), 0, Samples.Length - 1);
            float peak = Math.Min(Size.Y / 2, Samples[index] * Size.Y);
            DrawLine(new(x, Size.Y / 2 - peak), new(x, Size.Y / 2 + peak), new Color("#ba9aff"));
        }
        foreach (var beat in Beats)
        {
            float x = (float)(beat.Time / (Samples.Length / 100.0) * Size.X);
            DrawLine(new(x, 0), new(x, beat.Strength > 1 ? 17 : 8), new Color("#eb8cce"));
        }
        foreach (var item in Transitions)
        {
            float x = (float)(item.Time / (Samples.Length / 100.0) * Size.X);
            DrawLine(new(x, Size.Y - 15), new(x, Size.Y),
                item.Kind is EventKind.BandCleared or EventKind.CavernBlocked or EventKind.CavernReturn
                    ? new Color("#bb83f3") : new Color("#63e8ff"), 2);
        }
    }
}
