using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TiaMcpServer.Setup;

/// <summary>
/// The one window of the setup. It only shows things and starts <see cref="ServerProgram"/>; every
/// text and decision comes from a class without a user interface, which the tests cover.
/// </summary>
internal sealed class SetupWindow : Form
{
    private static readonly Color Good = Color.FromArgb(16, 124, 16);
    private static readonly Color Problem = Color.FromArgb(164, 38, 44);
    private static readonly Color Secondary = Color.FromArgb(96, 96, 96);

    private readonly ServerProgram _server;
    private readonly InstalledProgram? _installed;
    private readonly ActionResult? _resultOfUpdate;
    private readonly TableLayoutPanel _checkRows = CreateRows("checks", columns: 3);
    private readonly TableLayoutPanel _updateRow = CreateRows("new-version", columns: 3);
    private readonly System.Windows.Forms.Timer _serverWatch = new() { Interval = 2000 };
    private readonly TableLayoutPanel _appRows = CreateRows("apps", columns: 3);
    private readonly RadioButton[] _accessModes;
    private readonly Button _connect;
    private readonly Button _copyReport;
    private readonly TextBox _result;

    private DoctorReply? _doctor;
    private List<AppChoice> _apps = [];
    private ActionResult[] _lastResults = [];
    private bool _isBusy;
    private bool? _serverRuns;

    /// <param name="installed">Null for a copy from the release zip, which has no updates.</param>
    public SetupWindow(ServerProgram server, InstalledProgram? installed, string[] arguments)
    {
        _server = server;
        _installed = installed;
        _resultOfUpdate = installed is null
            ? null
            : UpdateTexts.DescribeRestart(arguments, installed.Version);

        Text = "TIA Portal MCP Setup";
        Name = "setup";
        Font = SystemFonts.MessageBoxFont;
        BackColor = SystemColors.Window;
        ForeColor = SystemColors.WindowText;
        StartPosition = FormStartPosition.CenterScreen;
        Padding = new Padding(Line);

        _accessModes =
        [
            .. AccessChoice.All.Select(choice => new RadioButton
            {
                Name = $"access-{choice.Mode}",
                Text = choice.Text,
                AutoSize = true,
                Tag = choice,
            }),
        ];
        _accessModes[0].Checked = true;
        _connect = CreateButton("connect", "Connect");
        _copyReport = CreateButton("copy-report", "Copy report");
        _result = new TextBox
        {
            Name = "result",
            AccessibleName = "Result",
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = SystemColors.Window,
            BorderStyle = BorderStyle.FixedSingle,
            Dock = DockStyle.Fill,
            MinimumSize = new Size(0, Line * 5),
            Margin = new Padding(0, Line / 2, 0, 0),
        };
        _connect.Click += async (_, _) => await ConnectAsync();
        _copyReport.Click += (_, _) => CopyReport();
        AcceptButton = _connect;
        FormClosed += (_, _) => _serverWatch.Dispose();

        var page = CreateRows("page", columns: 1);
        page.Dock = DockStyle.Fill;
        page.AutoScroll = true;
        page.Controls.Add(CreateHeading("1. Your computer"));
        page.Controls.Add(_checkRows);
        page.Controls.Add(_updateRow);
        page.Controls.Add(CreateHeading("2. Connect to"));
        page.Controls.Add(_appRows);
        page.Controls.Add(CreateHeading("3. What may the AI do?"));
        page.Controls.AddRange(_accessModes);
        page.Controls.Add(CreateButtonRow(_connect, _copyReport));
        page.Controls.Add(_result);

        // The result takes the space that the rows above it leave.
        for (var row = 0; row < page.Controls.Count; row++)
        {
            page.RowStyles.Add(
                page.Controls[row] == _result
                    ? new RowStyle(SizeType.Percent, 100)
                    : new RowStyle(SizeType.AutoSize)
            );
        }

        Controls.Add(page);

        var screen = Screen.PrimaryScreen.WorkingArea.Size;
        ClientSize = new Size(Line * 42, Math.Min(Line * 46, screen.Height - Line * 4));
        MinimumSize = new Size(Line * 32, Line * 24);
    }

    /// <summary>
    /// The height of a text line. Windows gives a larger font on a scaled display, so every distance
    /// that is a multiple of it fits without any other scaling.
    /// </summary>
    private int Line => Font.Height;

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await RunAsync("Checking this computer...", async () =>
        {
            await RefreshChecksAsync();
            await RefreshAppsAsync();
            SelectAccessMode(AppChoices.AccessModeAtStart(_apps));
            ShowApps(app => AppChoices.IsTickedAtStart(app, _apps));
            return _resultOfUpdate is not null ? Keep(_resultOfUpdate)
                : _apps.Count == 0
                    ? "No AI app can be connected, because TIA Portal MCP does not run. See the first section."
                : AppChoices.DescribeFirstStep(_apps);
        });
        if (_installed is not null)
        {
            await LookForUpdateAsync(_installed);
        }
    }

    private async Task ConnectAsync()
    {
        var ticked = ReadTickedApps();
        var mode = ((AccessChoice)_accessModes.Single(option => option.Checked).Tag).Mode;
        await RunAsync("Connecting...", async () =>
        {
            var results = new List<ActionResult>();
            var connected = false;
            foreach (var app in _apps.Where(app => ticked.Contains(app.State.Id)))
            {
                var answer = await _server.RunAsync(app.ConnectArguments(mode));
                results.Add(ChangeResult.DescribeConnect(app.State.Name, answer));
                connected |= answer.ExitCode == 0;
            }

            var text = Keep([.. results]);
            if (connected)
            {
                text +=
                    "\n\nThen open your project in TIA Portal and ask the AI app: \"Which TIA project is open?\" TIA Portal asks whether to allow the access. Choose \"Yes to all\".";
            }

            await RefreshAppsAsync();
            ShowApps(app => ticked.Contains(app.State.Id));
            return text;
        });
    }

    private async Task DisconnectAsync(AppChoice app)
    {
        var ticked = ReadTickedApps();
        await RunAsync("Disconnecting...", async () =>
        {
            var answer = await _server.RunAsync(app.DisconnectArguments());
            ticked.Remove(app.State.Id);
            await RefreshAppsAsync();
            ShowApps(other => ticked.Contains(other.State.Id));
            return Keep(ChangeResult.DescribeDisconnect(app.State.Name, answer));
        });
    }

    private Task AddToGroupAsync(string sid) =>
        RunAsync("Waiting for Windows...", async () => Keep(await OpennessGroup.AddAsync(sid)));

    /// <summary>The window is ready meanwhile, because an answer can take long behind a firewall.</summary>
    private async Task LookForUpdateAsync(InstalledProgram installed)
    {
        string? version;
        try
        {
            version = await installed.FindUpdateAsync();
        }
        catch (Exception)
        {
            // Many engineering computers have no internet access, and everything else works without it.
            ShowUpdate(UpdateTexts.NotChecked);
            return;
        }

        if (version is not null)
        {
            _serverWatch.Tick += (_, _) => WatchServer(installed, version);
            _serverWatch.Start();
            WatchServer(installed, version);
        }
    }

    /// <summary>Offers the update only while no AI app uses the files that it replaces.</summary>
    private void WatchServer(InstalledProgram installed, string version)
    {
        // While the window is busy, it may have started the server itself.
        if (_isBusy)
        {
            return;
        }

        bool serverRuns;
        using (var free = ServerLock.TryTake(_server.Folder))
        {
            serverRuns = free is null;
        }

        if (serverRuns == _serverRuns)
        {
            return;
        }

        _serverRuns = serverRuns;
        var button = CreateButton("update", "Update");
        button.Enabled = !serverRuns;
        button.Click += async (_, _) => await UpdateAsync(installed);
        ShowUpdate(
            UpdateTexts.DescribeAvailable(version),
            UpdateTexts.DescribeHint(serverRuns),
            button
        );
    }

    private Task UpdateAsync(InstalledProgram installed) =>
        RunAsync(UpdateTexts.DescribeDownload(0), async () =>
        {
            try
            {
                IProgress<int> progress = new Progress<int>(percent =>
                    ShowResult(UpdateTexts.DescribeDownload(percent))
                );
                await installed.DownloadUpdateAsync(progress.Report);

                // Kept until this program ends, so that no AI app starts the server in between.
                using var serverLock = ServerLock.TryTake(_server.Folder);
                if (serverLock is null)
                {
                    return UpdateTexts.StartedMeanwhile;
                }

                installed.RestartWithUpdate();
                return "";
            }
            catch (Exception ex)
            {
                // Whatever went wrong, the installed version still works.
                return Keep(UpdateTexts.DescribeFailure(ex));
            }
        });

    private void CopyReport()
    {
        var report = SupportReport.Build(
            _doctor,
            _apps,
            _lastResults,
            Environment.OSVersion.VersionString
        );
        try
        {
            Clipboard.SetText(report);
            ShowResult(SupportReport.DescribeCopy(_doctor, _lastResults));
        }
        catch (ExternalException)
        {
            ShowResult(
                "Another program is using the clipboard. Please select Copy report once more."
            );
        }
    }

    /// <summary>Keeps the results for the report, and returns their text for the window.</summary>
    private string Keep(params ActionResult[] results)
    {
        _lastResults = results;
        return string.Join("\n\n", results.Select(result => result.Message));
    }

    /// <summary>Blocks the window while the work runs, and shows the text that the work returns.</summary>
    private async Task RunAsync(string progress, Func<Task<string>> work)
    {
        SetBusy(true);
        ShowResult(progress);
        try
        {
            ShowResult(await work());
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        UseWaitCursor = busy;
        _checkRows.Enabled = !busy;
        _updateRow.Enabled = !busy;
        _appRows.Enabled = !busy;
        _copyReport.Enabled = !busy;
        foreach (var option in _accessModes)
        {
            option.Enabled = !busy;
        }

        _connect.Enabled = !busy && ReadTickedApps().Count > 0;
    }

    private void ShowResult(string text)
    {
        _result.Text = text.Replace("\n", "\r\n");
        _result.Select(0, 0);
    }

    private async Task RefreshChecksAsync()
    {
        var answer = await _server.RunAsync("doctor", "--json", "--verbose");
        _doctor = ServerReply.Parse<DoctorReply>(answer.Output);
        ShowChecks(
            _doctor is null
                ? [ComputerChecks.DescribeNoAnswer(answer)]
                : ComputerChecks.Describe(_doctor)
        );
    }

    private async Task RefreshAppsAsync()
    {
        var answer = await _server.RunAsync("clients", "--json");
        _apps = ServerReply.Parse<ClientsReply>(answer.Output) is { } reply
            ? AppChoices.From(reply, _server.FilePath)
            : [];
    }

    private void ShowChecks(IEnumerable<CheckLine> lines)
    {
        ReplaceRows(
            _checkRows,
            lines.SelectMany(line =>
            {
                Button? button = null;
                if (line.SidToAdd is { } sid)
                {
                    button = CreateButton("add-me", "Add me");
                    button.Click += async (_, _) => await AddToGroupAsync(sid);
                }

                return CreateLine(
                    line.IsGood ? "\u2714" : "\u26A0",
                    line.IsGood ? "In order" : "Problem",
                    line.IsGood ? Good : Problem,
                    line.Text,
                    line.Hint,
                    button
                );
            })
        );
    }

    private void ShowUpdate(string text, string? hint = null, Button? button = null) =>
        ReplaceRows(_updateRow, CreateLine("\u2139", "Information", Secondary, text, hint, button));

    /// <summary>The cells of one line in the first section, with the hint below the text.</summary>
    private Control?[] CreateLine(
        string symbol,
        string meaning,
        Color color,
        string text,
        string? hint,
        Button? button
    )
    {
        var mark = CreateText(symbol);
        mark.ForeColor = color;
        mark.AccessibleName = meaning;

        var label = CreateText(text);
        label.MaximumSize = new Size(Line * 32, 0);
        var hintLabel = CreateText(hint ?? "");
        hintLabel.ForeColor = Secondary;
        hintLabel.Visible = hint is not null;
        hintLabel.Margin = new Padding(label.Margin.Left, 0, label.Margin.Right, Line / 3);
        hintLabel.MaximumSize = label.MaximumSize;
        return [mark, label, button, null, hintLabel, null];
    }

    private void ShowApps(Func<AppChoice, bool> isTicked)
    {
        ReplaceRows(
            _appRows,
            _apps.SelectMany(app =>
            {
                var tick = new CheckBox
                {
                    Name = $"app-{app.State.Id}",
                    Text = app.State.Name,
                    AutoSize = true,
                    Anchor = AnchorStyles.Left,
                    Enabled = app.CanConnect,
                    Checked = app.CanConnect && isTicked(app),
                    Tag = app.State.Id,
                };
                tick.CheckedChanged += (_, _) => _connect.Enabled = ReadTickedApps().Count > 0;

                var status = CreateText(app.Message);
                status.Name = $"status-{app.State.Id}";
                status.Enabled = app.CanConnect;
                status.MaximumSize = new Size(Line * 20, 0);

                LinkLabel? disconnect = null;
                if (app.CanDisconnect)
                {
                    disconnect = new LinkLabel
                    {
                        Name = $"disconnect-{app.State.Id}",
                        Text = "Disconnect",
                        AccessibleName = $"Disconnect {app.State.Name}",
                        AutoSize = true,
                        Anchor = AnchorStyles.Left,
                    };
                    disconnect.LinkClicked += async (_, _) => await DisconnectAsync(app);
                }

                return new Control?[] { tick, status, disconnect };
            })
        );
    }

    private HashSet<string> ReadTickedApps() =>
        [
            .. _appRows
                .Controls.OfType<CheckBox>()
                .Where(tick => tick.Checked)
                .Select(tick => (string)tick.Tag),
        ];

    private void SelectAccessMode(string mode)
    {
        foreach (var option in _accessModes)
        {
            option.Checked = ((AccessChoice)option.Tag).Mode == mode;
        }
    }

    private static void ReplaceRows(TableLayoutPanel rows, IEnumerable<Control?> cells)
    {
        rows.SuspendLayout();
        foreach (var old in rows.Controls.Cast<Control>().ToList())
        {
            old.Dispose();
        }

        var cell = 0;
        foreach (var control in cells)
        {
            if (control is not null)
            {
                rows.Controls.Add(control, cell % rows.ColumnCount, cell / rows.ColumnCount);
            }

            cell++;
        }

        rows.ResumeLayout();
    }

    private static TableLayoutPanel CreateRows(string name, int columns) =>
        new()
        {
            Name = name,
            ColumnCount = columns,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = Padding.Empty,
        };

    private Label CreateHeading(string text) =>
        new()
        {
            Text = text,
            Font = new Font(Font, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, Line / 2, 0, Line / 4),
        };

    private static Label CreateText(string text) =>
        new()
        {
            Text = text,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            UseMnemonic = false,
        };

    private Button CreateButton(string name, string text) =>
        new()
        {
            Name = name,
            Text = text,
            AutoSize = true,
            Padding = new Padding(Line / 2, Line / 8, Line / 2, Line / 8),
            FlatStyle = FlatStyle.System,
            Anchor = AnchorStyles.Left,
        };

    private FlowLayoutPanel CreateButtonRow(params Control[] buttons)
    {
        var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, Line / 2, 0, 0) };
        row.Controls.AddRange(buttons);
        return row;
    }
}
