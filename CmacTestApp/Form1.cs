using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Diagnostics;
using System.Security.Cryptography;


namespace Mag
{
    public partial class Form1 : Form
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] 
        private static extern bool AllocConsole();

        // Constants and configurations
        //private const string masterKeyHex = "2B7E151628AED2A6ABF7158809CF4F3C";
        private readonly List<ChannelConfig> _channels = new()
        {
            new ChannelConfig(1, "CAN-A"),
            new ChannelConfig(2, "CAN-B")
        };

        private readonly List<PduConfig> _pdus = new()
        {
            new PduConfig(101, "Engine State", 1, 8),
            new PduConfig(102, "Airbag", 1, 8),
            new PduConfig(201, "ABS", 2, 8),
            new PduConfig(202, "Steer Angle", 2, 8),
            new PduConfig(203, "Handbrake", 2, 8)
        };

        // Core components
        private byte[] _masterKey = Array.Empty<byte>();
        private IMessageBus _bus = new SecOCBus();
        private NetworkSimulator? _net;
        private IAuthenticator _auth = new CmacAuthenticator();
        private KeySchedule _keys;
        private readonly IFreshnessValueProvider _fvp = new FreshnessValueProvider();
        private SecOCSender _sender;
        private Router _router;
        private SecurityStateManager _security;
        private readonly Diagnostics _diag = new();
        private SecOCMessageGenerator _generator;
        private List<SecOCReceiver> _receivers = new();
        private bool _configLogged = false;
        private bool _stopSimulationWarningShown = false;
        private bool _ignoreModeChange = false;


        // UI components (now as fields)
        private RichTextBox rtbSender = new();
        private RichTextBox rtbReceiver = new();
        private RichTextBox rtbControl = new();
        private readonly System.Windows.Forms.Timer _senderTimer = new();
        private readonly System.Windows.Forms.Timer _routerTimer = new();
        private readonly System.Windows.Forms.Timer _elapsedTimer = new();
        private DateTime _startTime;
        private CheckBox chkSimNet = new();
        private ComboBox cmbMode = new();
        private Label lblElapsed = new();


        // Replay mode
        private List<SecOCMessage> _preloaded = new();
        private bool _useReplay = false;
        private int _replayIndex = 0;


        private bool _startClicked = false;
        private bool _stopClicked = false;
        private bool _preloadClicked = false;
        private bool _securityOnClicked = true;
        private bool _securityOffClicked = false;
        private SimulationConfig _config;
        
        // Dashboard
        private PictureBox pbAbs, pbEngine, pbSteer, pbBrake, pbAirbag;
        private readonly Dictionary<ushort, int> _errorCounts = new();
        private readonly Dictionary<ushort, int> _totalCounts = new();

        public Form1()
        {
            AllocConsole();

            // Load config as early as possible
            try
            {
                _config = SimulationConfig.Load("config.json");
                LogControl($"Config loaded: macLen={_config.MacLen}, rotateEvery={_config.RotateEvery}, window={_config.Window}, attackRate={_config.AttackRate}");
            }

            catch (Exception ex)
            {
                MessageBox.Show("Config load error (constructor): " + ex.Message);
                // fallback to defaults
                _config = new SimulationConfig();
            }

            InitializeCoreComponents();
            InitializeComponent();
            BuildUi();
            WireTimers();
            _security.Enable();

        }

        private void InitializeCoreComponents()
        {
            _masterKey = ConvertHexStringToBytes(_config.MasterKey);
            _keys = new KeySchedule(_masterKey, rotateEvery: _config.RotateEvery);
            _auth = new CmacAuthenticator();
            _sender = new SecOCSender(_fvp, _auth, _keys, _pdus, macLen: _config.MacLen);
            _security = new SecurityStateManager(_diag, _sender);
            _router = new Router(_bus);
            _generator = new SecOCMessageGenerator(_sender, 
                _pdus.Select(p => p.PduId), 
                _channels.Select(c => c.ChannelId));
        }

        private void BuildUi()
        {
            Text = "SecOC Simulator";
            Width = 1610;
            Height = 610;
            BackColor = Color.FromArgb(25, 25, 25); // overall dark background

            // ===== Top Panel =====
            var pnlTop = new Panel
            {
                Location = new Point(0, 0),
                Width = Width,
                Height = 55,
                BackColor = Color.FromArgb(45, 45, 48)
            };
            Controls.Add(pnlTop);

            // Button helper
            Func<string, Point, Button> createButton = (text, location) =>
            {
                return new Button
                {
                    Text = text,
                    Location = location,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.FromArgb(70, 70, 70),
                    ForeColor = Color.White,
                    Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                    Width = 100,
                    Height = 35
                };
            };

            var btnStart = createButton("Start", new Point(10, 10));
            btnStart.Click += BtnStart_Click;

            var btnStop = createButton("Stop", new Point(120, 10));
            btnStop.Click += BtnStop_Click;

            var btnSecOn = createButton("Sec ON", new Point(230, 10));
            btnSecOn.Click += (_, __) =>
            {
                if (_securityOnClicked)
                {
                    MessageBox.Show("Security is already ON!");
                    return;
                }
                _security.Enable();
                LogControl("== Security: ON ==");
                Logger.Log("== Security: ON ==");
                _securityOnClicked = true;
                _securityOffClicked = false;
            };

            var btnSecOff = createButton("Sec OFF", new Point(340, 10));
            btnSecOff.Click += (_, __) =>
            {
                if (_securityOffClicked)
                {
                    MessageBox.Show("Security is already OFF!");
                    return;
                }
                _security.Disable();
                LogControl("== Security: OFF ==");
                Logger.Log("== Security: OFF ==");
                _securityOnClicked = false;
                _securityOffClicked = true;
            };

            // Combobox
            cmbMode = new ComboBox
            {
                Items = { "Live", "Replay" },
                SelectedIndex = 0,
                Location = new Point(450, 12),
                Width = 120,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 11f)
            };

            cmbMode.SelectedIndexChanged += (s, e) =>
            {
                if (_ignoreModeChange) return;

                string mode = cmbMode.SelectedItem?.ToString() ?? "Unknown";
                
                if (!_startClicked && mode == "Replay" && _preloaded.Count == 0)
                {
                    MessageBox.Show("You need to preload messages first!");
                    _ignoreModeChange = true;
                    cmbMode.SelectedIndex = 0;
                    _ignoreModeChange = false;
                    return;
                }

                else if (_startClicked)
                {
                    if (!_stopSimulationWarningShown)
                    {
                        MessageBox.Show("You need to stop the simulation first!");
                        _stopSimulationWarningShown = true; // mark that we've shown it
                    }

                    _ignoreModeChange = true;
                    // Reset to previous valid mode
                    cmbMode.SelectedIndex = (mode == "Replay") ? 0 : 1;
                    _ignoreModeChange = false;

                    return;
                }

                else
                {
                    _stopSimulationWarningShown = false;
                }

                LogControl($"== Mode selected: {mode} ==");
                Logger.Log($"Mode changed to: {mode}");
                UpdateReceiversContext();
            };

            var btnPreload = createButton("Preload 150", new Point(580, 10));
            btnPreload.Click += (_, __) =>
            {
                if (_preloadClicked)
                {
                    MessageBox.Show("Can't click preload twice in a row!");
                    return;
                }
                BtnPreload_Click(_, __);
                LogControl("== Preload 150 triggered ==");
                Logger.Log("== Preload 150 triggered ==");
                _preloadClicked = true;
            };

            // Bigger checkbox
            chkSimNet = new CheckBox
            {
                Checked = false,
                Location = new Point(720, 12),
                Width = 36,  // larger
                Height = 36, // larger
                FlatStyle = FlatStyle.Flat
            };
            var lblSim = new Label
            {
                Text = "Sim Network + Attacks",
                Location = new Point(765, 15),
                AutoSize = true,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 11f, FontStyle.Bold)
            };
            chkSimNet.CheckedChanged += (_, __) =>
            {
                bool enabled = chkSimNet.Checked;
                if (_net != null) _net.Enabled = enabled;
                if (enabled) foreach (var r in _receivers) r.Reset();
                LogControl($"Sim Network+Attacks {(enabled ? "Enabled" : "Disabled")}");
                Logger.Log($"Sim Network+Attacks {(enabled ? "Enabled" : "Disabled")}");
                UpdateReceiversContext();
            };

            var btnDiag = createButton("Diagnostics", new Point(950, 10));
            btnDiag.Click += (_, __) =>
            {
                MessageBox.Show(_diag.Snapshot(), "SecOC Diagnostics");
                Logger.Log("=== SecOC Diagnostics Snapshot ===");
                Logger.Log(_diag.Snapshot());
            };

            // ===== Graph Buttons Panel =====
            var pnlGraphs = new Panel
            {
                Location = new Point(0, 55),
                Width = Width,
                Height = 50,
                BackColor = Color.FromArgb(35, 35, 38)
            };
            Controls.Add(pnlGraphs);

            // Graph buttons helper
            Func<string, Point, Button> createGraphButton = (text, location) =>
            {
                return new Button
                {
                    Text = text,
                    Location = location,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.FromArgb(70, 70, 70),
                    ForeColor = Color.White,
                    Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                    Width = 120,
                    Height = 35
                };
            };

            var btnGraphLatency = createGraphButton("Latency", new Point(10, 10));
            var btnGraphVerify = createGraphButton("Verify Latency", new Point(140, 10));
            var btnGraphErrors = createGraphButton("Error Rate", new Point(280, 10));
            var btnGraphThroughput = createGraphButton("Throughput", new Point(420, 10));

            pnlGraphs.Controls.AddRange(new Control[] { btnGraphLatency, btnGraphVerify, btnGraphErrors, btnGraphThroughput });

            btnGraphLatency.Click += (_, __) => ShowGraph("SecOC_Trace.csv", "graph_latency.png", GraphGenerator.GenerateLatencyGraph, "Latency Graph");
            btnGraphVerify.Click += (_, __) => ShowGraph("SecOC_Trace.csv", "graph_verif_latency.png", GraphGenerator.GenerateVerificationLatencyGraph, "Verification Graph");
            btnGraphErrors.Click += (_, __) => ShowGraph("SecOC_Trace.csv", "graph_errors.png", GraphGenerator.GenerateErrorRateGraph, "Error Rate Graph");
            btnGraphThroughput.Click += (_, __) => ShowGraph("SecOC_Trace.csv", "graph_throughput.png", GraphGenerator.GenerateThroughputGraph, "Throughput Graph");

            lblElapsed = new Label
            {
                Text = "Time: 00:00",
                Location = new Point(1070, 12),
                AutoSize = true,
                Font = new Font("Segoe UI", 14f, FontStyle.Bold),
                ForeColor = Color.LightGreen
            };

            pnlTop.Controls.AddRange(new Control[]
            {
                btnStart, btnStop, btnSecOn, btnSecOff,
                cmbMode, btnPreload, chkSimNet, lblSim,
                btnDiag, lblElapsed
            });

            // ===== RichTextBoxes =====
            Func<Point, Size, RichTextBox> createRtb = (location, size) =>
            {
                return new RichTextBox
                {
                    Location = location,
                    Size = size,
                    ReadOnly = true,
                    Font = new Font("Consolas", 12f), // bigger and bold
                    BorderStyle = BorderStyle.FixedSingle
                };
            };

            rtbSender = createRtb(new Point(10, 110), new Size(550, 450));
            rtbSender.BackColor = Color.FromArgb(210, 210, 210); // lighter gray
            rtbSender.ForeColor = Color.White;

            rtbReceiver = createRtb(new Point(570, 110), new Size(550, 450));
            rtbReceiver.BackColor = Color.FromArgb(210, 210, 210); // lighter gray
            rtbReceiver.ForeColor = Color.White;

            rtbControl = createRtb(new Point(1130, 110), new Size(450, 450));
            rtbControl.BackColor = Color.Black; // control log stays black
            rtbControl.ForeColor = Color.FromArgb(210, 210, 210);
            //rtbControl.Font = new Font("Consolas", 12f, FontStyle.Bold);


            Controls.AddRange(new Control[] { rtbSender, rtbReceiver, rtbControl });

            pbAbs = new PictureBox
            {
                Image = Image.FromFile("icons/abs.png"), 
                Location = new Point(600, 0),
                Visible = false
            };

            pbEngine = new PictureBox
            {
                Image = Image.FromFile("icons/engine.png"), 
                Location = new Point(680, 0),
                Visible = false
            };

            pbSteer = new PictureBox
            {
                Image = Image.FromFile("icons/steer.png"), 
                Location = new Point(760, 0),
                Visible = false
            };

            pbBrake = new PictureBox
            {
                Image = Image.FromFile("icons/brake.png"), 
                Location = new Point(840, 0),
                Visible = false
            };

            pbAirbag = new PictureBox
            {
                Image = Image.FromFile("icons/airbag.png"), 
                Location = new Point(920, 0),
                Visible = false
            };

            var pictureBoxes = new[] { pbAbs, pbEngine, pbSteer, pbBrake, pbAirbag };
            foreach (var pb in pictureBoxes)
            {
                pb.Size = new Size(50, 50);
                pb.SizeMode = PictureBoxSizeMode.Zoom;
            }


            pnlGraphs.Controls.Add(pbAbs);
            pnlGraphs.Controls.Add(pbEngine);
            pnlGraphs.Controls.Add(pbSteer);
            pnlGraphs.Controls.Add(pbBrake);
            pnlGraphs.Controls.Add(pbAirbag);
        }

        private void WireTimers()
        {
            _senderTimer.Interval = 300; _senderTimer.Tick += SenderTimer_Tick;
            _routerTimer.Interval = 100; _routerTimer.Tick += RouterTimer_Tick;
            _elapsedTimer.Interval = 1000; _elapsedTimer.Tick += ElapsedTimer_Tick;
        }

        private void BuildReceivers()
        {
            // Only build receivers if not already present
            if (_receivers != null && _receivers.Count > 0) return;

            _receivers = new List<SecOCReceiver>();
            
            Mode selectedMode = cmbMode.SelectedItem?.ToString() == "Replay" ? Mode.Replay : Mode.Live;
            bool simEnabled = chkSimNet.Checked;

            foreach (var pdu in _pdus)
            {
                var receiver = new SecOCReceiver(
                    pdu.ChannelId,
                    new ushort[] { pdu.PduId },
                    _auth,
                    _keys,
                    new FreshnessPolicy(),
                    _security,
                    _diag,
                    selectedMode,          // Mode parameter
                    simEnabled     // simEnabled / security default
                );

                receiver.OnVerificationResult += (msg, vr) =>
                {
                    LogReceiverLine($"[{DateTime.Now:HH:mm:ss.fff}] CH:{msg.ChannelId} PDUs:[{string.Join(',', msg.DestPdus)}] PAY:{ToHex(msg.Payload)} FRESH:{ToHex(msg.Freshness):X4} MAC:{ToHex(msg.Mac)} SI:{msg.SessionIndex} Status:{vr.Status}", vr.Status);
                    Logger.TracePdu("RX", msg, vr);
                };

                //Subscribe receiver to router so it receives messages
                _router.Subscribe(pdu.PduId, receiver.OnMessage);

                _receivers.Add(receiver);

                Logger.Log($"Receiver created for PDU {pdu.PduId} on Channel {pdu.ChannelId}");
            }
        }


        private void BtnStart_Click(object? sender, EventArgs e)
        {
            
            if (_startClicked == true)
            {
                MessageBox.Show("Start is already clicked!");
                return;
            }

            try  {
                
                if (_net == null && chkSimNet.Checked)
                    {
                        _net = new NetworkSimulator(_bus, new NetworkParams());

                        Logger.LogConfiguration("Network.DropRate", "3%");
                        Logger.LogConfiguration("Network.DuplicateRate", "7%");
                        Logger.LogConfiguration("Network.MaxDelay", "150ms");
                        Logger.LogConfiguration("Network.ReorderRate", "15%");
                        Logger.LogConfiguration("Network.AttackBitFlip", "8%");
                        Logger.LogConfiguration("Network.AttackReplace", "6%");
                        Logger.LogConfiguration("Network.AttackOldFreshness", "6%");
                    }
                
                if (!_configLogged)
                {
                    // --- Log Configuration ---
                    Logger.LogConfiguration("Mode", cmbMode.SelectedItem?.ToString() ?? "Live");
                    Logger.LogConfiguration("NetworkSimulation", chkSimNet.Checked ? "Enabled" : "Disabled");
                    Logger.LogConfiguration("SecurityState", _security.State.ToString());
                    Logger.LogConfiguration("KeyRotation", "Every 20 freshness values");
                    Logger.LogConfiguration("MACLength", "8 bytes");

                    // --- Log PDUs and Channels ---
                    foreach (var pdu in _pdus)
                        Logger.LogConfiguration($"PDU_{pdu.PduId}", $"{pdu.Name} (Ch{pdu.ChannelId}, MacLen:{pdu.MacLen})");

                    foreach (var channel in _channels)
                        Logger.LogConfiguration($"Channel_{channel.ChannelId}", channel.Name);

                    // --- Network Simulator ---


                    _configLogged = true; // mark as done
                }


                // --- Security Initialization ---
                if (!_configLogged)
                {
                    _security.Initialize();
                    Logger.Log("SECURITY: Initialized");
                }

                // --- Replay Mode ---
                _useReplay = cmbMode.SelectedItem?.ToString() == "Replay";
                _replayIndex = 0;

                Logger.Log("=== Session Configuration ===");
                
                if (!_configLogged)
                {
                    Logger.LogConfiguration("ReplayMode", _useReplay ? "Enabled" : "Disabled");
                }

                if (_useReplay && _preloaded.Count == 0)
                {
                    _preloaded = _generator.GenerateBatch(150);
                    Logger.LogConfiguration("ReplayMessages", "150 (generated)");
                }
                
                else if (_useReplay)
                {
                    Logger.LogConfiguration("ReplayMessages", $"{_preloaded.Count} (preloaded)");
                }
                Console.WriteLine(_net != null ? $"{_net.Enabled}" : "Network simulator not initialized");


                // --- Initialize timers ---
                _startTime = DateTime.Now;
                _elapsedTimer.Start();
                
                if (_useReplay)
                    _senderTimer.Stop();
                else
                    _senderTimer.Start();

                _routerTimer.Start();

                // --- Build receivers only if not yet subscribed ---
                if (!_pdus.All(p => _router.IsSubscribed(p.PduId)))
                {
                    BuildReceivers();
                }

                LogControl("== Sender & Router started ==");
                LogSenderLine("== Sender started ==");
                LogReceiverLine("== Router started ==");
            }

            catch (Exception ex)
            {
                Logger.Log($"Startup failed: {ex}");
                MessageBox.Show($"Failed to start: {ex.Message}", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            _startClicked = true;
            _stopClicked = false;
        }


        private void BtnStop_Click(object? sender, EventArgs e)
        {
            if (_stopClicked == true)
                {
                    MessageBox.Show("Stop is already clicked!");
                    return;
                }
            
            _senderTimer.Stop(); _routerTimer.Stop(); _elapsedTimer.Stop(); lblElapsed.Text = "Time: 00:00";

            LogSenderLine("== Sender stopped =="); LogReceiverLine("== Router stopped =="); LogControl("== Sender and Router stopped ==");
            
            _startClicked = false;
            _stopClicked = true;
            _securityOnClicked = false;
            _securityOffClicked = false;
            _preloadClicked = false;
            _net = null;
        }

        private async void BtnPreload_Click(object? sender, EventArgs e)
        {  
            try
            {
                var batch = _generator.GenerateBatch(150);
                
                // Create replay set with 30% duplicates only in Replay mode
                if (cmbMode.SelectedItem?.ToString() == "Replay")
                    _preloaded = _generator.CreateReplaySet(batch, duplicateRate: 0.30);
                
                else
                    _preloaded = batch; // Live: no duplicates
                
                _replayIndex = 0;
                
                // Track how many messages were received by the receiver
                var totalMessages = _preloaded.Count;
                var receivedCount = 0;

                // Simple receiver callback for counting
                Action<SecOCMessage> onReceived = msg =>
                {
                    receivedCount++;
                    
                    if (receivedCount == totalMessages)
                    {
                        // All messages received
                        Logger.LogConfiguration("PreloadedMessages", $"{_preloaded.Count} messages (duplicates applied if Replay)");
                        MessageBox.Show("Replay set preloaded!", "Preload");
                    }
                };

                foreach (var msg in _preloaded)
                {
                    if (_net != null) _net.Inject(msg);
                    
                    else _bus.Enqueue(msg);
                    
                    LogSenderLine($"[{DateTime.Now:HH:mm:ss.fff}] CH:{msg.ChannelId} PDUs:[{string.Join(',', msg.DestPdus)}] PAY:{ToHex(msg.Payload)} FRESH:{ToHex(msg.Freshness):X4} MAC:{ToHex(msg.Mac)} SI:{msg.SessionIndex}");

                    foreach (var pduId in msg.DestPdus)
                    {
                        var receiver = _receivers.FirstOrDefault(r => r.PduIds.Contains(pduId));
                        var verificationResult = SecOCMessageVerifier.Verify(msg, _auth, _keys);
                        Logger.TracePdu("Preload", msg, verificationResult);
                        receiver?.OnMessage(msg); // recompute MAC & freshness
                        onReceived(msg);
                    }
                }

                //Logger.LogConfiguration("PreloadedMessages", $"{_preloaded.Count} messages (duplicates applied if Replay)");
                //MessageBox.Show("Replay set preloaded", "Preload", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Logger.Log($"Preload failed: {ex}");
                MessageBox.Show($"Failed to preload: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }    
        }

        private void SenderTimer_Tick(object? sender, EventArgs e)
        {
            if (_sender is null) return;
            var msg = _generator!.RandomMessage();
            if (_net is null) _bus.Enqueue(msg); else _net.Inject(msg);

            string line = $"[{DateTime.Now:HH:mm:ss.fff}] CH:{msg.ChannelId} PDUs:[{string.Join(',', msg.DestPdus)}] PAY:{ToHex(msg.Payload)} FRESH:{ToHex(msg.Freshness)} MAC:{ToHex(msg.Mac)} SI:{msg.SessionIndex}";
            LogSenderLine(line);
            Logger.Log($"SENDER: {line}");
            var verificationResult = SecOCMessageVerifier.Verify(msg, _auth, _keys);
            Logger.TracePdu("TX", msg, verificationResult);
        }

        private void RouterTimer_Tick(object? sender, EventArgs e)
        {
            // progress network delivery
            _net?.Tick();

            if (_useReplay && _preloaded.Count > 0)
            {
                if (_replayIndex < _preloaded.Count)
                {
                    var replayMsg = _preloaded[_replayIndex++];

                    if (_net != null)
                        _net.Inject(replayMsg);
                    else
                        _bus.Enqueue(replayMsg);

                    // Ensure proper verification via receivers
                    foreach (var pduId in replayMsg.DestPdus)
                    {
                        var receiver = _receivers.FirstOrDefault(r => r.PduIds.Contains(pduId));
                        receiver?.OnMessage(replayMsg);
                    }

                    // Sender log
                    LogSenderLine($"[{DateTime.Now:HH:mm:ss.fff}] REPLAY CH:{replayMsg.ChannelId} PDUs:[{string.Join(',', replayMsg.DestPdus)}] PAY:{ToHex(replayMsg.Payload)} FRESH:{ToHex(replayMsg.Freshness)} MAC:{ToHex(replayMsg.Mac)} SI:{replayMsg.SessionIndex}");
                    Logger.Log($"REPLAY: CH:{replayMsg.ChannelId} PDUs:[{string.Join(',', replayMsg.DestPdus)}] PAY:{ToHex(replayMsg.Payload)} FRESH:{ToHex(replayMsg.Freshness)} MAC:{ToHex(replayMsg.Mac)} SI:{replayMsg.SessionIndex}");
                }
            }

            InjectNsyncMessages();

            // route as many as are available up to a small budget to keep UI responsive
            int budget = 10;
            for (int i = 0; i < budget; i++)
            {
                if (_router is null) break;
                if (!_router.TryRouteOne()) break;
            }
        }

        private void ElapsedTimer_Tick(object? sender, EventArgs e)
        {
            var elapsed = DateTime.Now - _startTime; lblElapsed.Text = $"Time: {elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
        }
        
        private void LogSenderLine(string text) { rtbSender.SelectionColor = Color.DarkBlue; rtbSender.AppendText(text + Environment.NewLine); rtbSender.ScrollToCaret(); }

        private void LogReceiverLine(string text, VerificationStatus status = VerificationStatus.Ok)
        {
            ushort pduId = 0;
            
            var match = System.Text.RegularExpressions.Regex.Match(text, @"PDUs:\[(\d+)\]");
            if (match.Success)
            {
                ushort.TryParse(match.Groups[1].Value, out pduId);
            }


            if (pduId > 0)
            {
                if (!_totalCounts.ContainsKey(pduId))
                {
                    _totalCounts[pduId] = 0;
                    _errorCounts[pduId] = 0;
                }

                _totalCounts[pduId]++;
                if (status != VerificationStatus.Ok)
                    _errorCounts[pduId]++;

                // Engine 
                if (pduId == 101)
                {
                    if (_errorCounts[pduId] >= 1 || (_totalCounts[pduId] > 10 && _errorCounts[pduId] * 100 / _totalCounts[pduId] > 10))
                        pbEngine.Visible = true;

                    else pbEngine.Visible = false;
                }

                // Engine 
                if (pduId == 102)
                {
                    if (_errorCounts[pduId] >= 5 || (_totalCounts[pduId] > 10 && _errorCounts[pduId] * 100 / _totalCounts[pduId] > 10))
                        pbAirbag.Visible = true;

                    else pbAirbag.Visible = false;
                }

                // ABS
                if (pduId == 201)
                {
                    if (_errorCounts[pduId] >= 3 || (_totalCounts[pduId] > 10 && _errorCounts[pduId] * 100 / _totalCounts[pduId] > 20))
                    {
                        pbAbs.Visible = true;
                    }
                }

                // Steering 
                if (pduId == 202)
                {
                    if (_errorCounts[pduId] >= 2 || (_totalCounts[pduId] > 10 && _errorCounts[pduId] * 100 / _totalCounts[pduId] > 15))
                        pbSteer.Visible = true;

                    else pbSteer.Visible = false;
                }

                // Brake 
                if (pduId == 203)
                {
                    if (_errorCounts[pduId] >= 8 || (_totalCounts[pduId] > 10 && _errorCounts[pduId] * 100 / _totalCounts[pduId] > 15))
                        pbBrake.Visible = true;

                    else pbBrake.Visible = false;
                }
            }
            


            if (rtbReceiver.IsDisposed) return;

            if (rtbReceiver.InvokeRequired)
            {
                rtbReceiver.Invoke((MethodInvoker)(() => LogReceiverLine(text, status)));
                return;
            }
            
            try
            {
                Color color = status switch
                {
                    VerificationStatus.Ok => Color.DarkGreen,
                    VerificationStatus.MacMismatch => Color.Red,
                    VerificationStatus.StaleFreshness => Color.Orange,
                    VerificationStatus.NotSynchronized => Color.Blue,
                    VerificationStatus.SecurityOff => Color.Gray,
                    _ => Color.Black
                };

                rtbReceiver.SelectionColor = color;
                //rtbReceiver.AppendText($"[{DateTime.Now:HH:mm:ss.fff}] {text}\n");
                rtbReceiver.AppendText(text + Environment.NewLine);
                rtbReceiver.ScrollToCaret();

                // Force immediate UI update
                Application.DoEvents();
            }

            catch (Exception ex)
            {
                Debug.WriteLine($"Logging error: {ex.Message}");
            }
        }

        private void LogControl(string text)
        {
            if (rtbControl.IsDisposed) return;
            rtbControl.SelectionColor = Color.LightGray;
            rtbControl.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\n");
            rtbControl.ScrollToCaret();
        }

        private void UpdateReceiversContext()
        {
            var mode = (cmbMode.SelectedItem?.ToString() == "Replay") ? Mode.Replay : Mode.Live;
            var sim = chkSimNet.Checked;
            foreach (var r in _receivers)
                r.UpdateContext(mode, sim);
        }

        private void ShowGraph(string csvFileName, string graphFileName, Action<string, string> generator, string title)
        {
            string csv = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, csvFileName);
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, graphFileName);
        
            try
            {
                // Generate the graph first
                generator(csv, path);
        
                if (!File.Exists(path) || new FileInfo(path).Length == 0)
                {
                    MessageBox.Show($"Graph file is missing or empty: {path}");
                    return;
                }
        
                // Load a copy of the image to avoid file lock issues
                using (var img = Image.FromFile(path))
                {
                    // Clone the bitmap to release the file handle immediately
                    Bitmap bmp = new Bitmap(img);
        
                    PictureBox pb = new PictureBox
                    {
                        Image = bmp,
                        SizeMode = PictureBoxSizeMode.StretchImage,
                        Dock = DockStyle.Fill
                    };
        
                    Form graphForm = new Form
                    {
                        Size = new Size(850, 450),
                        StartPosition = FormStartPosition.CenterParent,
                        Text = title
                    };
                    graphForm.Controls.Add(pb);
                    graphForm.Show();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error generating or displaying graph '{title}': {ex.Message}");
            }
        }

        private void InjectNsyncMessages()
        {
            if (!_useReplay) return;                            // only in replay modes
            if (_preloaded.Count == 0 || _receivers.Count == 0) return;

            // 10% chance per tick to inject an older message
            if (CryptoNextDouble() < 0.10)
            {
                var idx = CryptoNextInt(0, Math.Max(1, _preloaded.Count / 2));
                var oldMsg = _preloaded[idx];

                // If sim is enabled, let network simulate timing; else enqueue directly
                if (_net != null) _net.Inject(oldMsg);
                else _bus.Enqueue(oldMsg);

                foreach (var pduId in oldMsg.DestPdus)
                    _receivers.FirstOrDefault(r => r.PduIds.Contains(pduId))?.OnMessage(oldMsg);

                LogSenderLine($"[NSYNC] Re-injected old CH:{oldMsg.ChannelId} PDUs:[{string.Join(',', oldMsg.DestPdus)}] FRESH:{ToHex(oldMsg.Freshness)}");
            }
        }

        private static double CryptoNextDouble()
        {
            // return double in [0,1)
            // Use 0..Int32.MaxValue and divide
            int v = RandomNumberGenerator.GetInt32(0, int.MaxValue);
            return v / (double)int.MaxValue;
        }

        private static int CryptoNextInt(int minInclusive, int maxExclusive)
        {
            return RandomNumberGenerator.GetInt32(minInclusive, maxExclusive);
        }

        private static string ToHex(byte[] data) => BitConverter.ToString(data).Replace("-", "");
        private static byte[] ConvertHexStringToBytes(string hex) => Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
    }
}