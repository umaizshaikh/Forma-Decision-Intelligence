using System.Text.Json;
using System.Text.RegularExpressions;
using System.Linq;

var builder = WebApplication.CreateBuilder(args);

// Load configuration
var config = builder.Configuration.GetSection("Aps");
var clientId = config["ClientId"] ?? throw new InvalidOperationException("APS ClientId not configured.");
var callbackUrl = config["CallbackUrl"] ?? "http://localhost:8080/callback";
var scopes = config["Scopes"] ?? "data:read account:read";
var accountId = config["AccountId"] ?? throw new InvalidOperationException("ACC AccountId not configured.");

// IMPORTANT: do NOT hardcode your client secret in code.
var clientSecret = Environment.GetEnvironmentVariable("APS_CLIENT_SECRET")
                   ?? throw new InvalidOperationException("Set APS_CLIENT_SECRET environment variable to your APS client secret.");

var app = builder.Build();
app.Urls.Add("http://localhost:8080");

// Enable static files (for nicer UI pages if needed later)
app.UseDefaultFiles();
app.UseStaticFiles();

// simple in-memory token store for demo
string? latestAccessToken = null;

// Home redirects to dashboard
app.MapGet("/", () => Results.Redirect("/dashboard"));

// Step 1: redirect to Autodesk authorize
app.MapGet("/login", (HttpContext http) =>
{
    var state = Guid.NewGuid().ToString("N");

    var authorizeUrl =
        "https://developer.api.autodesk.com/authentication/v2/authorize" +
        "?response_type=code" +
        $"&client_id={Uri.EscapeDataString(clientId)}" +
        $"&redirect_uri={Uri.EscapeDataString(callbackUrl)}" +
        $"&scope={Uri.EscapeDataString(scopes)}" +
        $"&state={Uri.EscapeDataString(state)}";

    return Results.Redirect(authorizeUrl);
});

// Step 2: callback – exchange code for token, then go to /projects
app.MapGet("/callback", async (HttpContext http) =>
{
    var code = http.Request.Query["code"].ToString();
    var error = http.Request.Query["error"].ToString();

    if (!string.IsNullOrEmpty(error))
        return Results.Content($"OAuth error: {error}", "text/plain");

    if (string.IsNullOrEmpty(code))
        return Results.Content("Missing authorization code.", "text/plain");

    using var client = new HttpClient();

    var tokenRequest = new HttpRequestMessage(HttpMethod.Post, "https://developer.api.autodesk.com/authentication/v2/token")
    {
        Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["code"] = code,
            ["redirect_uri"] = callbackUrl
        })
    };

    var tokenResponse = await client.SendAsync(tokenRequest);
    var tokenContent = await tokenResponse.Content.ReadAsStringAsync();

    if (!tokenResponse.IsSuccessStatusCode)
        return Results.Content($"Token request failed: {tokenResponse.StatusCode}\n{tokenContent}", "text/plain");

    using var jsonDoc = JsonDocument.Parse(tokenContent);
    var root = jsonDoc.RootElement;

    latestAccessToken = root.GetProperty("access_token").GetString();

    // After successful login, go to the dashboard UI
    return Results.Redirect("/dashboard");
});

// Dashboard UI with modern-looking layout
app.MapGet("/dashboard", () =>
{
    var html = """
        <!doctype html>
        <html lang="en">
        <head>
          <meta charset="utf-8" />
          <title>ACC Project Dashboard</title>
          <meta name="viewport" content="width=device-width, initial-scale=1" />
          <style>
            * { box-sizing: border-box; margin: 0; padding: 0; }
            body {
              font-family: system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif;
              background: #0f172a;
              color: #e5e7eb;
              height: 100vh;
              display: flex;
              flex-direction: column;
            }
            header {
              padding: 16px 24px;
              display: flex;
              align-items: center;
              justify-content: space-between;
              border-bottom: 1px solid #1f2937;
              background: linear-gradient(90deg, #111827, #020617);
            }
            .title { font-size: 20px; font-weight: 600; }
            .subtitle { font-size: 12px; color: #9ca3af; }
            .btn {
              padding: 8px 16px;
              border-radius: 9999px;
              border: 1px solid #4b5563;
              background: #1f2937;
              color: #e5e7eb;
              font-size: 14px;
              cursor: pointer;
              display: inline-flex;
              align-items: center;
              gap: 8px;
            }
            .btn:hover { background: #374151; }
            .btn-secondary {
              background: transparent;
              border-color: #374151;
              color: #9ca3af;
            }
            .btn-secondary:hover {
              background: #111827;
              color: #e5e7eb;
            }
            main {
              flex: 1;
              display: grid;
              grid-template-columns: 280px 1fr;
              min-height: 0;
            }
            .sidebar {
              border-right: 1px solid #1f2937;
              background: radial-gradient(circle at top, #0b1120, #020617);
              padding: 16px 12px;
              overflow-y: auto;
            }
            .sidebar h2 {
              font-size: 14px;
              text-transform: uppercase;
              letter-spacing: 0.1em;
              color: #6b7280;
              margin-bottom: 8px;
            }
            .search {
              margin-bottom: 12px;
            }
            .search input {
              width: 100%;
              padding: 6px 10px;
              border-radius: 9999px;
              border: 1px solid #374151;
              background: #020617;
              color: #e5e7eb;
              font-size: 13px;
            }
            .search input:focus {
              outline: 2px solid #22c55e33;
              border-color: #22c55e;
            }
            .project-list {
              display: flex;
              flex-direction: column;
              gap: 4px;
            }
            .project-item {
              border-radius: 10px;
              padding: 8px 10px;
              cursor: pointer;
              border: 1px solid transparent;
              display: flex;
              flex-direction: column;
              gap: 2px;
            }
            .project-item:hover {
              background: #111827;
              border-color: #1f2937;
            }
            .project-item.active {
              background: #064e3b;
              border-color: #22c55e;
            }
            .project-name {
              font-size: 13px;
              font-weight: 500;
            }
            .project-meta {
              font-size: 11px;
              color: #9ca3af;
            }
            .content {
              padding: 16px 20px;
              overflow-y: auto;
            }
            .split {
              display: grid;
              grid-template-columns: 1.1fr 1fr;
              gap: 12px;
            }
            .cards {
              display: grid;
              grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
              gap: 12px;
              margin-top: 12px;
            }
            .card {
              border-radius: 16px;
              background: radial-gradient(circle at top left, #0f172a, #020617);
              border: 1px solid #1f2937;
              padding: 14px 14px 12px 14px;
            }
            .card-header {
              display: flex;
              justify-content: space-between;
              align-items: center;
              margin-bottom: 6px;
            }
            .card-title {
              font-size: 13px;
              font-weight: 500;
            }
            .card-badge {
              font-size: 11px;
              padding: 2px 8px;
              border-radius: 9999px;
              background: #022c22;
              color: #6ee7b7;
            }
            .card-body {
              font-size: 12px;
              color: #9ca3af;
            }
            .folders {
              margin-top: 16px;
            }
            .folders-header {
              display: flex;
              justify-content: space-between;
              align-items: center;
              margin-bottom: 6px;
            }
            .folder-list {
              border-radius: 12px;
              border: 1px solid #1f2937;
              background: #020617;
              overflow: hidden;
            }
            .folder-row {
              display: flex;
              justify-content: space-between;
              padding: 8px 10px;
              border-bottom: 1px solid #111827;
              font-size: 12px;
            }
            .folder-row:last-child {
              border-bottom: none;
            }
            .folder-name {
              display: flex;
              align-items: center;
              gap: 6px;
            }
            .folder-icon {
              width: 16px;
              height: 16px;
              border-radius: 4px;
              background: linear-gradient(135deg, #22c55e, #16a34a);
            }
            .status-dot {
              width: 8px;
              height: 8px;
              border-radius: 9999px;
              background: #22c55e;
              box-shadow: 0 0 0 4px #22c55e33;
            }
            .pill {
              font-size: 10px;
              padding: 2px 8px;
              border-radius: 9999px;
              border: 1px solid #374151;
              color: #9ca3af;
            }
            .muted { color: #6b7280; }
            .error {
              margin-top: 12px;
              padding: 10px 12px;
              border-radius: 10px;
              background: #450a0a;
              border: 1px solid #b91c1c;
              font-size: 12px;
            }
            .empty-state {
              margin-top: 40px;
              text-align: center;
              color: #6b7280;
              font-size: 13px;
            }
            .section-title {
              font-size: 14px;
              font-weight: 600;
              margin-top: 12px;
              margin-bottom: 6px;
            }
            .flex-row {
              display: flex;
              gap: 8px;
              align-items: center;
              flex-wrap: wrap;
            }
            .table-like {
              border-radius: 12px;
              border: 1px solid #1f2937;
              background: #020617;
              overflow: hidden;
            }
            .table-row {
              display: grid;
              grid-template-columns: 2fr 1fr 1fr;
              gap: 8px;
              padding: 8px 10px;
              border-bottom: 1px solid #111827;
              font-size: 12px;
            }
            .table-row.header {
              background: #0b1224;
              font-weight: 600;
              color: #9ca3af;
            }
            .table-row:last-child {
              border-bottom: none;
            }
            /* AI Assistant Chat */
            .ai-chat-btn {
              position: fixed;
              bottom: 24px;
              right: 24px;
              width: 56px;
              height: 56px;
              border-radius: 9999px;
              background: linear-gradient(135deg, #3b82f6, #2563eb);
              border: none;
              color: white;
              font-size: 24px;
              cursor: pointer;
              box-shadow: 0 4px 12px rgba(59, 130, 246, 0.4);
              z-index: 1000;
              display: flex;
              align-items: center;
              justify-content: center;
            }
            .ai-chat-btn:hover {
              background: linear-gradient(135deg, #2563eb, #1d4ed8);
              box-shadow: 0 6px 16px rgba(59, 130, 246, 0.5);
            }
            .ai-chat-panel {
              position: fixed;
              bottom: 90px;
              right: 24px;
              width: 400px;
              max-height: 600px;
              border-radius: 16px;
              background: radial-gradient(circle at top left, #0f172a, #020617);
              border: 1px solid #1f2937;
              box-shadow: 0 8px 24px rgba(0, 0, 0, 0.5);
              z-index: 1001;
              display: none;
              flex-direction: column;
            }
            .ai-chat-panel.open {
              display: flex;
            }
            .ai-chat-header {
              padding: 14px 16px;
              border-bottom: 1px solid #1f2937;
              display: flex;
              justify-content: space-between;
              align-items: center;
            }
            .ai-chat-title {
              font-size: 14px;
              font-weight: 600;
              display: flex;
              align-items: center;
              gap: 8px;
            }
            .ai-chat-close {
              background: transparent;
              border: none;
              color: #9ca3af;
              cursor: pointer;
              font-size: 20px;
              padding: 0;
              width: 24px;
              height: 24px;
              display: flex;
              align-items: center;
              justify-content: center;
            }
            .ai-chat-close:hover {
              color: #e5e7eb;
            }
            .ai-chat-messages {
              flex: 1;
              overflow-y: auto;
              padding: 12px;
              display: flex;
              flex-direction: column;
              gap: 12px;
            }
            .ai-message {
              padding: 10px 12px;
              border-radius: 12px;
              font-size: 13px;
              line-height: 1.5;
            }
            .ai-message.user {
              background: #1f2937;
              align-self: flex-end;
              max-width: 80%;
            }
            .ai-message.assistant {
              background: #0b1224;
              border: 1px solid #1f2937;
              align-self: flex-start;
              max-width: 85%;
            }
            .ai-chat-input-area {
              padding: 12px;
              border-top: 1px solid #1f2937;
              display: flex;
              gap: 8px;
            }
            .ai-chat-input {
              flex: 1;
              padding: 8px 12px;
              border-radius: 8px;
              border: 1px solid #374151;
              background: #020617;
              color: #e5e7eb;
              font-size: 13px;
            }
            .ai-chat-send {
              padding: 8px 16px;
              border-radius: 8px;
              border: 1px solid #3b82f6;
              background: #3b82f6;
              color: white;
              font-size: 13px;
              cursor: pointer;
            }
            .ai-chat-send:hover {
              background: #2563eb;
            }
            .ai-chat-send:disabled {
              opacity: 0.5;
              cursor: not-allowed;
            }
            /* Viewer Styles */
            .viewer-container {
              margin-top: 16px;
              border-radius: 12px;
              border: 1px solid #1f2937;
              background: #020617;
              overflow: hidden;
              display: none;
            }
            .viewer-container.active {
              display: block;
            }
            .viewer-header {
              padding: 10px 14px;
              border-bottom: 1px solid #1f2937;
              display: flex;
              justify-content: space-between;
              align-items: center;
              background: #0b1224;
            }
            .viewer-title {
              font-size: 13px;
              font-weight: 600;
            }
            .viewer-wrapper {
              position: relative;
              width: 100%;
              height: 500px;
              background: #000;
            }
            #viewerDiv {
              width: 100%;
              height: 100%;
            }
            .viewer-loading {
              position: absolute;
              top: 50%;
              left: 50%;
              transform: translate(-50%, -50%);
              color: #9ca3af;
              font-size: 14px;
            }
            /* QA Report Styles */
            .qa-report-container {
              margin-top: 16px;
              border-radius: 12px;
              border: 1px solid #1f2937;
              background: #020617;
              display: none;
            }
            .qa-report-container.active {
              display: block;
            }
            .qa-report-header {
              padding: 12px 16px;
              border-bottom: 1px solid #1f2937;
              display: flex;
              justify-content: space-between;
              align-items: center;
              background: #0b1224;
            }
            .qa-report-title {
              font-size: 14px;
              font-weight: 600;
            }
            .qa-report-actions {
              display: flex;
              gap: 8px;
            }
            .qa-report-content {
              padding: 16px;
              max-height: 600px;
              overflow-y: auto;
            }
            .qa-report-section {
              margin-bottom: 20px;
            }
            .qa-report-section-title {
              font-size: 13px;
              font-weight: 600;
              margin-bottom: 8px;
              color: #6ee7b7;
            }
            .qa-report-table {
              width: 100%;
              border-collapse: collapse;
              font-size: 12px;
            }
            .qa-report-table th {
              background: #0b1224;
              padding: 8px 10px;
              text-align: left;
              border-bottom: 1px solid #1f2937;
              color: #9ca3af;
              font-weight: 600;
            }
            .qa-report-table td {
              padding: 8px 10px;
              border-bottom: 1px solid #111827;
            }
            .qa-report-table tr:hover {
              background: #0b1224;
            }
            .qa-report-props {
              font-family: monospace;
              font-size: 11px;
              color: #9ca3af;
              max-width: 400px;
              overflow-x: auto;
            }
            .qa-report-stats {
              display: grid;
              grid-template-columns: repeat(auto-fit, minmax(150px, 1fr));
              gap: 12px;
              margin-bottom: 16px;
            }
            .qa-report-stat {
              padding: 10px;
              border-radius: 8px;
              background: #0b1224;
              border: 1px solid #1f2937;
            }
            .qa-report-stat-label {
              font-size: 11px;
              color: #9ca3af;
              margin-bottom: 4px;
            }
            .qa-report-stat-value {
              font-size: 18px;
              font-weight: 600;
              color: #6ee7b7;
            }
          </style>
          <script src="https://developer.api.autodesk.com/modelderivative/v2/viewers/7.*/viewer3D.min.js"></script>
        </head>
        <body>
          <header>
            <div>
              <div class="title">ACC Project Dashboard</div>
              <div class="subtitle">3-legged OAuth · Autodesk Construction Cloud</div>
            </div>
            <div style="display:flex; gap:10px;">
              <button class="btn-secondary btn" onclick="refreshData()" title="Refresh projects & folders">
                <span>Refresh</span>
              </button>
              <button class="btn" onclick="startLogin()">
                <span>Sign in with Autodesk</span>
              </button>
            </div>
          </header>
          <main>
            <aside class="sidebar">
              <h2>Projects</h2>
              <div class="search">
                <input id="projectSearch" type="text" placeholder="Search projects..." oninput="renderProjects()" />
              </div>
              <div id="projectList" class="project-list"></div>
            </aside>
            <section class="content">
              <div id="summary">
                <div class="muted">Select a project to see its structure, or sign in to load projects.</div>
              </div>
              <div class="split" style="margin-top:12px;">
                <div>
                  <div id="cards" class="cards"></div>
                  <div id="folders" class="folders" style="display:none;">
                    <div class="folders-header">
                      <div class="muted">Top-level folders</div>
                      <div id="folderMeta" class="pill"></div>
                    </div>
                    <div id="folderList" class="folder-list"></div>
                  </div>
                </div>
                <div>
                  <div class="section-title">Drawings</div>
                  <div class="flex-row" style="margin-bottom:6px;">
                    <input id="drawingSearch" type="text" placeholder="Search drawings..." oninput="renderDrawings()"
                      style="padding:6px 10px;border-radius:8px;border:1px solid #374151;background:#020617;color:#e5e7eb;font-size:12px;width:200px;">
                    <button class="btn-secondary btn" onclick="loadDrawings()" style="padding:6px 10px;font-size:12px;">Load drawings</button>
                  </div>
                  <div id="drawingList" class="project-list" style="max-height:260px;overflow:auto;border:1px solid #1f2937;border-radius:12px;padding:6px;"></div>
                  <div id="drawingInfo" style="margin-top:10px;"></div>
                </div>
              </div>

              <div class="section-title" style="margin-top:18px;">Objects</div>
              <div id="objectsSummary" class="cards"></div>
              <div class="table-like" id="objectsTable" style="display:none;">
                <div class="table-row header">
                  <div>Name</div><div>Category</div><div>Type</div>
                </div>
                <div id="objectsBody"></div>
              </div>

              <div class="section-title" style="margin-top:18px;">QA Report</div>
              <div id="qaReportContainer" class="qa-report-container">
                <div class="qa-report-header">
                  <div class="qa-report-title">Quality Assurance Report</div>
                  <div class="qa-report-actions">
                    <button class="btn-secondary btn" onclick="downloadQAReport()" style="padding:4px 10px;font-size:11px;">Download JSON</button>
                    <button class="btn-secondary btn" onclick="closeQAReport()" style="padding:4px 10px;font-size:11px;">Close</button>
                  </div>
                </div>
                <div id="qaReportContent" class="qa-report-content"></div>
              </div>

              <div class="section-title" style="margin-top:18px;">Drawing Viewer</div>
              <div id="viewerContainer" class="viewer-container">
                <div class="viewer-header">
                  <div class="viewer-title" id="viewerTitle">Loading viewer...</div>
                  <button class="btn-secondary btn" onclick="closeViewer()" style="padding:4px 10px;font-size:11px;">Close</button>
                </div>
                <div class="viewer-wrapper">
                  <div id="viewerDiv"></div>
                  <div id="viewerLoading" class="viewer-loading">Loading drawing...</div>
                </div>
              </div>

              <div id="error" class="error" style="display:none;"></div>
            </section>
          </main>

          <script>
            let projects = [];
            let selectedProjectId = null;
            let drawings = [];
            let selectedDrawingUrn = null;
            let selectedViewableGuid = null;
            let objectsCache = null;
            let lastPropsText = null;
            let viewer = null;

            function startLogin() {
              window.location.href = '/login';
            }

            async function loadProjects(resetSelection) {
              try {
                const res = await fetch('/projects', { cache: 'no-store' });
                const text = await res.text();
                if (!res.ok) {
                  showError('Failed to load projects', text);
                  return;
                }
                const json = JSON.parse(text);
                projects = (json.data || []).map(p => ({
                  id: p.id,
                  name: p.attributes?.name || 'Unnamed',
                  state: p.attributes?.state || 'unknown',
                  lastModified: p.attributes?.lastModifiedTime || null
                }));
                if (resetSelection) {
                  selectedProjectId = null;
                }
                if (!projects.length) {
                  document.getElementById('summary').innerHTML =
                    '<div class="empty-state">No projects found for this account / user.</div>';
                } else {
                  document.getElementById('summary').innerHTML =
                    '<span class="muted">Showing ' + projects.length + ' projects.</span>';
                }
                renderProjects();
              } catch (e) {
                showError('Unexpected error while loading projects', e.toString());
              }
            }

            function renderProjects() {
              const list = document.getElementById('projectList');
              const q = document.getElementById('projectSearch').value.toLowerCase();
              list.innerHTML = '';
              for (const p of projects) {
                if (q && !p.name.toLowerCase().includes(q)) continue;
                const item = document.createElement('div');
                item.className = 'project-item' + (p.id === selectedProjectId ? ' active' : '');
                item.onclick = () => selectProject(p);
                item.innerHTML = `
                  <div class="project-name">${p.name}</div>
                  <div class="project-meta">State: ${p.state}</div>
                `;
                list.appendChild(item);
              }
            }

            async function selectProject(p) {
              selectedProjectId = p.id;
              renderProjects();
              renderProjectCards(p);
              await loadTopFolders(p);
              // reset drawings/objects
              drawings = [];
              selectedDrawingUrn = null;
              selectedViewableGuid = null;
              objectsCache = null;
              renderDrawings();
              renderObjects();
            }

            function renderProjectCards(p) {
              const cards = document.getElementById('cards');
              cards.innerHTML = '';

              const overview = document.createElement('div');
              overview.className = 'card';
              overview.innerHTML = `
                <div class="card-header">
                  <div class="card-title">${p.name}</div>
                  <div class="card-badge">Active</div>
                </div>
                <div class="card-body">
                  <div style="display:flex;align-items:center;gap:8px;margin-bottom:4px;">
                    <div class="status-dot"></div>
                    <span>Connected to Autodesk Construction Cloud</span>
                  </div>
                  <div class="muted">Project ID:</div>
                  <div style="font-family:monospace;font-size:11px;">${p.id}</div>
                </div>
              `;

              const meta = document.createElement('div');
              meta.className = 'card';
              meta.innerHTML = `
                <div class="card-header">
                  <div class="card-title">Metadata</div>
                  <div class="pill">Read-only demo</div>
                </div>
                <div class="card-body">
                  <div><span class="muted">State:</span> ${p.state}</div>
                  <div><span class="muted">Last modified:</span> ${p.lastModified || 'n/a'}</div>
                </div>
              `;

              cards.appendChild(overview);
              cards.appendChild(meta);
            }

            async function loadTopFolders(p) {
              const foldersContainer = document.getElementById('folders');
              const list = document.getElementById('folderList');
              const meta = document.getElementById('folderMeta');
              const error = document.getElementById('error');

              foldersContainer.style.display = 'none';
              list.innerHTML = '';
              error.style.display = 'none';

              try {
                const res = await fetch('/projects/' + encodeURIComponent(p.id) + '/topfolders', { cache: 'no-store' });
                const text = await res.text();
                if (!res.ok) {
                  showError('Failed to load folder structure', text);
                  return;
                }
                const json = JSON.parse(text);
                const folders = (json.data || []).map(f => ({
                  id: f.id,
                  name: f.attributes?.name || 'Folder',
                  type: f.type
                }));

                if (!folders.length) {
                  foldersContainer.style.display = 'none';
                  return;
                }

                foldersContainer.style.display = 'block';
                meta.textContent = folders.length + ' top-level folder(s)';

                for (const f of folders) {
                  const row = document.createElement('div');
                  row.className = 'folder-row';
                  row.innerHTML = `
                    <div class="folder-name">
                      <div class="folder-icon"></div>
                      <span>${f.name}</span>
                    </div>
                    <div class="muted">${f.type}</div>
                  `;
                  list.appendChild(row);
                }
              } catch (e) {
                showError('Unexpected error while loading folders', e.toString());
              }
            }

            function showError(title, details) {
              const box = document.getElementById('error');
              box.style.display = 'block';
              box.innerHTML = '<strong>' + title + '</strong><br/><pre style="white-space:pre-wrap;margin-top:4px;">' +
                (details || '') + '</pre>';
            }

            async function refreshData() {
              await loadProjects(true);
            }

            async function loadDrawings() {
              if (!selectedProjectId) {
                showError('Select a project first', '');
                return;
              }
              const list = document.getElementById('drawingList');
              list.innerHTML = '<div class="muted" style="padding:6px;">Loading drawings...</div>';
              try {
                const res = await fetch('/api/projects/' + encodeURIComponent(selectedProjectId) + '/drawings', { cache: 'no-store' });
                const text = await res.text();
                if (!res.ok) {
                  showError('Failed to load drawings', text);
                  return;
                }
                drawings = JSON.parse(text);
                selectedDrawingUrn = null;
                selectedViewableGuid = null;
                objectsCache = null;
                renderDrawings();
              } catch (e) {
                showError('Unexpected error while loading drawings', e.toString());
              }
            }

            function renderDrawings() {
              const list = document.getElementById('drawingList');
              const q = (document.getElementById('drawingSearch')?.value || '').toLowerCase();
              list.innerHTML = '';
              const filtered = drawings.filter(d => !q || (d.name || '').toLowerCase().includes(q));
              if (!filtered.length) {
                list.innerHTML = '<div class="muted" style="padding:6px;">No drawings found.</div>';
                return;
              }
              for (const d of filtered) {
                const item = document.createElement('div');
                item.className = 'project-item' + (d.urn === selectedDrawingUrn ? ' active' : '');
                item.onclick = () => selectDrawing(d);
                item.innerHTML = `
                  <div class="project-name">${d.name}</div>
                    <div class="project-meta" style="font-size:11px;">URN: ${d.urn ? '...'+d.urn.slice(-12) : 'n/a'} ${!d.urn && d.storageUrn ? '(needs translation)' : ''}</div>
                `;
                list.appendChild(item);
              }
            }

            async function selectDrawing(d) {
              selectedDrawingUrn = d.urn;
              selectedViewableGuid = null;
              objectsCache = null;
              lastPropsText = null;
              renderDrawings();
              const info = document.getElementById('drawingInfo');
              info.innerHTML = '<div class="muted">Loading viewables...</div>';
              if (!d.urn) {
                info.innerHTML = `
                  <div class="error">Drawing has no derivative URN yet. Ensure it is processed.</div>
                  ${d.storageUrn ? `<div style="margin-top:6px;">
                    <button class="btn" style="padding:6px 10px;font-size:12px;" onclick="translateDrawing('${encodeURIComponent(d.id)}','${encodeURIComponent(d.storageUrn)}')">Translate now</button>
                  </div>` : '<div class="muted" style="margin-top:6px;">No storage URN found.</div>'}
                `;
                return;
              }
              try {
                const metaRes = await fetch('/api/drawings/' + encodeURIComponent(d.urn) + '/metadata', { cache: 'no-store' });
                const metaText = await metaRes.text();
                if (!metaRes.ok) {
                  showError('Failed to load metadata', metaText);
                  return;
                }
                const meta = JSON.parse(metaText);
                const viewables = meta.data?.metadata || [];
                // pick first 2d viewable
                const twoD = viewables.find(v => (v.role || '').toLowerCase().includes('2d')) || viewables[0];
                if (!twoD) {
                  info.innerHTML = '<div class="muted">No viewables found.</div>';
                  return;
                }
                selectedViewableGuid = twoD.guid;
                info.innerHTML = `
                  <div class="muted">Viewable: ${twoD.name || twoD.guid}</div>
                  <div class="muted" style="font-size:11px;">GUID: ${twoD.guid}</div>
                  <div style="margin-top:6px;">
                    <button class="btn" style="padding:6px 10px;font-size:12px;" onclick="loadObjects()">Load objects</button>
                    <button class="btn-secondary btn" style="padding:6px 10px;font-size:12px;" onclick="ruleCheckHeights()">Rule check</button>
                    <button class="btn-secondary btn" style="padding:6px 10px;font-size:12px;" onclick="loadViewer()">View drawing</button>
                    <button class="btn-secondary btn" style="padding:6px 10px;font-size:12px;" onclick="generateQAReport()">Generate QA report</button>
                  </div>
                `;
              } catch (e) {
                showError('Unexpected error while loading metadata', e.toString());
              }
            }

            async function loadObjects() {
              const info = document.getElementById('drawingInfo');
              if (!selectedDrawingUrn || !selectedViewableGuid) {
                showError('Select a drawing first', '');
                return;
              }
              info.innerHTML += '<div class="muted" style="margin-top:6px;">Loading properties...</div>';
              try {
                const propsRes = await fetch('/api/drawings/' + encodeURIComponent(selectedDrawingUrn) + '/' + encodeURIComponent(selectedViewableGuid) + '/properties', { cache: 'no-store' });
                const propsText = await propsRes.text();
                if (!propsRes.ok) {
                  showError('Failed to load properties', propsText);
                  return;
                }
                lastPropsText = propsText;
                // summarize server-side
                const sumRes = await fetch('/api/drawings/summarize', {
                  method: 'POST',
                  headers: { 'Content-Type': 'application/json' },
                  body: propsText
                });
                const sumText = await sumRes.text();
                if (!sumRes.ok) {
                  showError('Failed to summarize objects', sumText);
                  return;
                }
                objectsCache = JSON.parse(sumText);
                renderObjects();
              } catch (e) {
                showError('Unexpected error while loading objects', e.toString());
              }
            }

            function renderObjects() {
              const summary = document.getElementById('objectsSummary');
              const table = document.getElementById('objectsTable');
              const body = document.getElementById('objectsBody');
              summary.innerHTML = '';
              body.innerHTML = '';
              table.style.display = 'none';

              if (!objectsCache) {
                summary.innerHTML = '<div class="muted">Select a drawing and load objects.</div>';
                return;
              }

              const aec = objectsCache.aec || { total: 0, items: [] };
              const non = objectsCache.nonAec || { total: 0, items: [] };

              summary.innerHTML = `
                <div class="card">
                  <div class="card-header"><div class="card-title">AEC Objects</div><div class="card-badge">${aec.total}</div></div>
                  <div class="card-body muted">Walls, doors, windows, stairs, etc.</div>
                </div>
                <div class="card">
                  <div class="card-header"><div class="card-title">Other Objects</div><div class="card-badge">${non.total}</div></div>
                  <div class="card-body muted">Lines, circles, and non-AEC entities.</div>
                </div>
              `;

              const allRows = [...(aec.items || []), ...(non.items || [])];
              if (!allRows.length) return;

              for (const itm of allRows.slice(0, 400)) { // cap to keep UI light
                const row = document.createElement('div');
                row.className = 'table-row';
                row.innerHTML = `
                  <div>${escapeHtml(itm.name || '')}</div>
                  <div class="muted">${escapeHtml(itm.category || '')}</div>
                  <div class="muted">${escapeHtml(itm.type || '')}</div>
                `;
                body.appendChild(row);
              }
              table.style.display = 'block';
            }

            function escapeHtml(str) {
              return (str || '').replace(/[&<>"']/g, s => ({
                '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
              }[s] || s));
            }

            async function ruleCheckHeights() {
              const info = document.getElementById('drawingInfo');
              if (!selectedDrawingUrn || !selectedViewableGuid) {
                showError('Select a drawing first', '');
                return;
              }
              try {
                // ensure we have properties
                if (!lastPropsText) {
                  const propsRes = await fetch('/api/drawings/' + encodeURIComponent(selectedDrawingUrn) + '/' + encodeURIComponent(selectedViewableGuid) + '/properties', { cache: 'no-store' });
                  const propsText = await propsRes.text();
                  if (!propsRes.ok) {
                    showError('Failed to load properties', propsText);
                    return;
                  }
                  lastPropsText = propsText;
                }
                const verdict = analyzeHeights(lastPropsText);
                const box = document.getElementById('ruleResult') || (() => {
                  const div = document.createElement('div');
                  div.id = 'ruleResult';
                  div.className = 'card';
                  div.style.marginTop = '10px';
                  info.appendChild(div);
                  return div;
                })();
                if (verdict.failedDoors.length === 0 && verdict.doorsChecked > 0 && verdict.wallCount > 0) {
                  box.innerHTML = `
                    <div class="card-header"><div class="card-title">Rule check: Door height vs wall height</div><div class="card-badge" style="background:#064e3b;color:#a7f3d0;">Passed</div></div>
                    <div class="card-body">
                      All checked doors are lower than walls.<br/>
                      Doors checked: ${verdict.doorsChecked}, Walls considered: ${verdict.wallCount}.
                    </div>
                  `;
                } else {
                  if (verdict.doorsChecked === 0 || verdict.wallCount === 0) {
                    box.innerHTML = `
                      <div class="card-header"><div class="card-title">Rule check: Door height vs wall height</div><div class="card-badge" style="background:#3f1d2e;color:#fca5a5;">Not run</div></div>
                      <div class="card-body">Could not find doors or walls with height data to evaluate.</div>
                    `;
                  } else {
                    const list = verdict.failedDoors.map(d => `<li>${escapeHtml(d.name || 'Door')} (id: ${escapeHtml(String(d.id || ''))}), height=${d.height ?? 'n/a'} vs min wall ${verdict.minWallHeight ?? 'n/a'}</li>`).join('');
                    box.innerHTML = `
                      <div class="card-header"><div class="card-title">Rule check: Door height vs wall height</div><div class="card-badge" style="background:#3f1d2e;color:#fca5a5;">Failed</div></div>
                      <div class="card-body">
                        <div>Some doors are not lower than the walls (door height ≥ wall height):</div>
                        <ul style="margin-top:6px;margin-left:14px;">${list}</ul>
                        <div class="muted" style="margin-top:8px;">Doors checked: ${verdict.doorsChecked}, Walls considered: ${verdict.wallCount}, Min wall height: ${verdict.minWallHeight ?? 'n/a'}</div>
                      </div>
                    `;
                  }
                }
              } catch (e) {
                showError('Unexpected error during rule check', e.toString());
              }
            }

            function analyzeHeights(propsText) {
              let doc;
              try { doc = JSON.parse(propsText); } catch { return { failedDoors: [], doorsChecked: 0, wallCount: 0, minWallHeight: null }; }
              if (!doc?.data?.collection) return { failedDoors: [], doorsChecked: 0, wallCount: 0, minWallHeight: null };

              const doors = [];
              const walls = [];

              for (const item of doc.data.collection) {
                const name = item.name || '';
                // Check category in multiple possible locations
                let cat = '';
                if (item.properties) {
                  for (const bucket of Object.values(item.properties)) {
                    if (bucket && typeof bucket === 'object') {
                      if (bucket.Category) cat = String(bucket.Category);
                      else if (bucket.category) cat = String(bucket.category);
                      if (cat) break;
                    }
                  }
                }
                
                // Check if it's AEC_DOOR or AEC_WALL (case-insensitive)
                const catLower = cat.toLowerCase();
                const isDoor = catLower.includes('aec_door') || catLower.includes('door');
                const isWall = catLower.includes('aec_wall') || catLower.includes('wall');

                if (isDoor || isWall) {
                  const height = extractHeight(item.properties);
                  if (isDoor) {
                    doors.push({ id: item.objectid, name, height });
                  } else if (isWall && height !== null) {
                    walls.push(height);
                  }
                }
              }

              const minWallHeight = walls.length ? Math.min(...walls.filter(h => h !== null && h > 0)) : null;
              const failedDoors = [];

              if (minWallHeight !== null && doors.length > 0) {
                for (const d of doors) {
                  if (d.height === null || d.height <= 0) continue; // skip unknown/invalid heights
                  if (d.height >= minWallHeight) {
                    failedDoors.push(d);
                  }
                }
              }

              return {
                failedDoors,
                doorsChecked: doors.filter(d => d.height !== null && d.height > 0).length,
                wallCount: walls.length,
                minWallHeight
              };
            }

            function extractHeight(props) {
              if (!props || typeof props !== 'object') return null;
              // Look for Height property (case-insensitive) in all property buckets
              const heightKeys = ['height', 'Height', 'HEIGHT'];
              for (const bucket of Object.values(props)) {
                if (!bucket || typeof bucket !== 'object') continue;
                // First try exact match
                for (const key of heightKeys) {
                  if (bucket.hasOwnProperty(key)) {
                    const v = bucket[key];
                    if (typeof v === 'number' && v > 0) return v;
                    if (typeof v === 'string') {
                      const num = parseFloat(v);
                      if (!Number.isNaN(num) && num > 0) return num;
                    }
                  }
                }
                // Also check case-insensitive
                for (const [k, v] of Object.entries(bucket)) {
                  const keyLower = k.toLowerCase();
                  if (keyLower === 'height') {
                    if (typeof v === 'number' && v > 0) return v;
                    if (typeof v === 'string') {
                      const num = parseFloat(v);
                      if (!Number.isNaN(num) && num > 0) return num;
                    }
                  }
                }
              }
              return null;
            }

            async function translateDrawing(itemIdEnc, storageUrnEnc) {
              const info = document.getElementById('drawingInfo');
              info.innerHTML += '<div class="muted" style="margin-top:6px;">Submitting translation job...</div>';
              try {
                const res = await fetch('/api/projects/' + encodeURIComponent(selectedProjectId) + '/drawings/' + itemIdEnc + '/translate', {
                  method: 'POST',
                  headers: { 'Content-Type': 'application/json' },
                  body: JSON.stringify({ storageUrn: decodeURIComponent(storageUrnEnc) })
                });
                const text = await res.text();
                if (!res.ok) {
                  showError('Translation job failed', text);
                  return;
                }
                info.innerHTML += '<div class="muted" style="margin-top:6px;">Translation started. Wait a bit, then click "Load drawings" again to refresh URNs.</div>';
              } catch (e) {
                showError('Unexpected error while translating', e.toString());
              }
            }

            // Viewer functions
            async function loadViewer() {
              if (!selectedDrawingUrn || !selectedViewableGuid) {
                showError('Select a drawing first', '');
                return;
              }

              const container = document.getElementById('viewerContainer');
              const viewerDiv = document.getElementById('viewerDiv');
              const loading = document.getElementById('viewerLoading');
              const title = document.getElementById('viewerTitle');
              const drawing = drawings.find(d => d.urn === selectedDrawingUrn);

              container.classList.add('active');
              title.textContent = drawing ? `Viewing: ${drawing.name}` : 'Viewing drawing...';
              loading.style.display = 'block';
              viewerDiv.innerHTML = '';

              try {
                // Get access token (we need to pass it to the viewer)
                // For now, we'll use a proxy endpoint to get the token
                const tokenRes = await fetch('/api/viewer-token');
                const tokenText = await tokenRes.text();
                if (!tokenRes.ok) {
                  throw new Error('Failed to get access token: ' + tokenText);
                }
                const tokenData = JSON.parse(tokenText);
                const accessToken = tokenData.token;

                // Initialize viewer if not already done
                if (!viewer) {
                  const options = {
                    env: 'AutodeskProduction',
                    getAccessToken: (onTokenReady) => {
                      onTokenReady(accessToken, 3600);
                    }
                  };

                  Autodesk.Viewing.Initializer(options, () => {
                    viewer = new Autodesk.Viewing.GuiViewer3D(viewerDiv);
                    viewer.start();
                    loading.style.display = 'none';
                    loadModel();
                  });
                } else {
                  loading.style.display = 'none';
                  loadModel();
                }

                async function loadModel() {
                  try {
                    const documentId = 'urn:' + selectedDrawingUrn;
                    const options = {
                      env: 'AutodeskProduction',
                      getAccessToken: (onTokenReady) => {
                        onTokenReady(accessToken, 3600);
                      }
                    };

                    Autodesk.Viewing.Document.load(documentId, (doc) => {
                      const viewables = doc.getRoot().getDefaultGeometry();
                      if (viewables) {
                        viewer.loadDocumentNode(doc, viewables).then(() => {
                          loading.style.display = 'none';
                        });
                      } else {
                        // Try to find the specific viewable by GUID
                        const rootItem = doc.getRoot();
                        const viewable = rootItem.search({ type: 'geometry', role: '2d' })[0] || rootItem.search({ type: 'geometry' })[0];
                        if (viewable) {
                          viewer.loadDocumentNode(doc, viewable).then(() => {
                            loading.style.display = 'none';
                          });
                        } else {
                          throw new Error('No viewable found');
                        }
                      }
                    }, (error) => {
                      loading.textContent = 'Error loading model: ' + error.message;
                      console.error('Viewer error:', error);
                    }, options);
                  } catch (e) {
                    loading.textContent = 'Error: ' + e.toString();
                    console.error('Viewer load error:', e);
                  }
                }
              } catch (e) {
                loading.textContent = 'Error initializing viewer: ' + e.toString();
                console.error('Viewer init error:', e);
              }
            }

            function closeViewer() {
              const container = document.getElementById('viewerContainer');
              container.classList.remove('active');
              if (viewer) {
                viewer.finish();
                viewer = null;
              }
            }

            // QA Report functions
            async function generateQAReport() {
              if (!selectedDrawingUrn || !selectedViewableGuid) {
                showError('Select a drawing and load objects first', '');
                return;
              }

              const container = document.getElementById('qaReportContainer');
              const content = document.getElementById('qaReportContent');
              container.classList.add('active');
              content.innerHTML = '<div class="muted">Generating QA report...</div>';

              try {
                // Get full properties data
                if (!lastPropsText) {
                  const propsRes = await fetch('/api/drawings/' + encodeURIComponent(selectedDrawingUrn) + '/' + encodeURIComponent(selectedViewableGuid) + '/properties', { cache: 'no-store' });
                  const propsText = await propsRes.text();
                  if (!propsRes.ok) {
                    throw new Error('Failed to load properties: ' + propsText);
                  }
                  lastPropsText = propsText;
                }

                // Generate report
                const reportRes = await fetch('/api/qa-report', {
                  method: 'POST',
                  headers: { 'Content-Type': 'application/json' },
                  body: JSON.stringify({
                    properties: lastPropsText,
                    drawingName: drawings.find(d => d.urn === selectedDrawingUrn)?.name || 'Unknown',
                    projectName: projects.find(p => p.id === selectedProjectId)?.name || 'Unknown'
                  })
                });

                const reportText = await reportRes.text();
                if (!reportRes.ok) {
                  throw new Error('Failed to generate report: ' + reportText);
                }

                const report = JSON.parse(reportText);
                renderQAReport(report);
              } catch (e) {
                content.innerHTML = '<div class="error">Error generating report: ' + escapeHtml(e.toString()) + '</div>';
              }
            }

            function renderQAReport(report) {
              const content = document.getElementById('qaReportContent');
              const drawing = drawings.find(d => d.urn === selectedDrawingUrn);
              const project = projects.find(p => p.id === selectedProjectId);

              let html = `
                <div class="qa-report-stats">
                  <div class="qa-report-stat">
                    <div class="qa-report-stat-label">Total Objects</div>
                    <div class="qa-report-stat-value">${report.stats.totalObjects}</div>
                  </div>
                  <div class="qa-report-stat">
                    <div class="qa-report-stat-label">AEC Objects</div>
                    <div class="qa-report-stat-value">${report.stats.aecObjects}</div>
                  </div>
                  <div class="qa-report-stat">
                    <div class="qa-report-stat-label">Other Objects</div>
                    <div class="qa-report-stat-value">${report.stats.otherObjects}</div>
                  </div>
                  <div class="qa-report-stat">
                    <div class="qa-report-stat-label">Report Date</div>
                    <div class="qa-report-stat-value" style="font-size:12px;">${new Date().toLocaleDateString()}</div>
                  </div>
                </div>

                <div class="qa-report-section">
                  <div class="qa-report-section-title">Report Information</div>
                  <table class="qa-report-table">
                    <tr><td><strong>Project:</strong></td><td>${escapeHtml(project?.name || 'Unknown')}</td></tr>
                    <tr><td><strong>Drawing:</strong></td><td>${escapeHtml(drawing?.name || 'Unknown')}</td></tr>
                    <tr><td><strong>Drawing URN:</strong></td><td style="font-family:monospace;font-size:11px;">${escapeHtml(selectedDrawingUrn || 'N/A')}</td></tr>
                    <tr><td><strong>Viewable GUID:</strong></td><td style="font-family:monospace;font-size:11px;">${escapeHtml(selectedViewableGuid || 'N/A')}</td></tr>
                  </table>
                </div>
              `;

              // AEC Objects section
              if (report.aecObjects && report.aecObjects.length > 0) {
                html += `
                  <div class="qa-report-section">
                    <div class="qa-report-section-title">AEC Objects (${report.aecObjects.length})</div>
                    <table class="qa-report-table">
                      <thead>
                        <tr>
                          <th>Name</th>
                          <th>Category</th>
                          <th>Type</th>
                          <th>Properties</th>
                        </tr>
                      </thead>
                      <tbody>
                `;
                for (const obj of report.aecObjects.slice(0, 100)) { // Limit to 100 for performance
                  html += `
                    <tr>
                      <td>${escapeHtml(obj.name || 'N/A')}</td>
                      <td>${escapeHtml(obj.category || 'N/A')}</td>
                      <td>${escapeHtml(obj.type || 'N/A')}</td>
                      <td class="qa-report-props">${escapeHtml(JSON.stringify(obj.properties || {}, null, 2).substring(0, 200))}${JSON.stringify(obj.properties || {}).length > 200 ? '...' : ''}</td>
                    </tr>
                  `;
                }
                if (report.aecObjects.length > 100) {
                  html += `<tr><td colspan="4" style="text-align:center;color:#9ca3af;">... and ${report.aecObjects.length - 100} more objects</td></tr>`;
                }
                html += `
                      </tbody>
                    </table>
                  </div>
                `;
              }

              // Other Objects section
              if (report.otherObjects && report.otherObjects.length > 0) {
                html += `
                  <div class="qa-report-section">
                    <div class="qa-report-section-title">Other Objects (${report.otherObjects.length})</div>
                    <table class="qa-report-table">
                      <thead>
                        <tr>
                          <th>Name</th>
                          <th>Category</th>
                          <th>Type</th>
                          <th>Properties</th>
                        </tr>
                      </thead>
                      <tbody>
                `;
                for (const obj of report.otherObjects.slice(0, 100)) {
                  html += `
                    <tr>
                      <td>${escapeHtml(obj.name || 'N/A')}</td>
                      <td>${escapeHtml(obj.category || 'N/A')}</td>
                      <td>${escapeHtml(obj.type || 'N/A')}</td>
                      <td class="qa-report-props">${escapeHtml(JSON.stringify(obj.properties || {}, null, 2).substring(0, 200))}${JSON.stringify(obj.properties || {}).length > 200 ? '...' : ''}</td>
                    </tr>
                  `;
                }
                if (report.otherObjects.length > 100) {
                  html += `<tr><td colspan="4" style="text-align:center;color:#9ca3af;">... and ${report.otherObjects.length - 100} more objects</td></tr>`;
                }
                html += `
                      </tbody>
                    </table>
                  </div>
                `;
              }

              content.innerHTML = html;
              window.qaReportData = report; // Store for download
            }

            function downloadQAReport() {
              if (!window.qaReportData) {
                showError('No report data available', '');
                return;
              }

              const dataStr = JSON.stringify(window.qaReportData, null, 2);
              const dataBlob = new Blob([dataStr], { type: 'application/json' });
              const url = URL.createObjectURL(dataBlob);
              const link = document.createElement('a');
              link.href = url;
              const drawing = drawings.find(d => d.urn === selectedDrawingUrn);
              const filename = `qa-report-${(drawing?.name || 'drawing').replace(/[^a-z0-9]/gi, '_')}-${Date.now()}.json`;
              link.download = filename;
              link.click();
              URL.revokeObjectURL(url);
            }

            function closeQAReport() {
              const container = document.getElementById('qaReportContainer');
              container.classList.remove('active');
              window.qaReportData = null;
            }

            // If user is already logged in and redirected here, load projects automatically
            window.addEventListener('load', () => {
              loadProjects();
            });

            // AI Assistant Chat
            let chatMessages = [];
            function toggleChat() {
              const panel = document.getElementById('aiChatPanel');
              panel.classList.toggle('open');
            }

            async function sendChatMessage() {
              const input = document.getElementById('aiChatInput');
              const message = input.value.trim();
              if (!message) return;

              const messagesDiv = document.getElementById('aiChatMessages');
              const sendBtn = document.getElementById('aiChatSend');

              // Add user message
              const userMsg = document.createElement('div');
              userMsg.className = 'ai-message user';
              userMsg.textContent = message;
              messagesDiv.appendChild(userMsg);
              input.value = '';
              sendBtn.disabled = true;

              // Add loading message
              const loadingMsg = document.createElement('div');
              loadingMsg.className = 'ai-message assistant';
              loadingMsg.textContent = 'Thinking...';
              loadingMsg.id = 'aiLoading';
              messagesDiv.appendChild(loadingMsg);
              messagesDiv.scrollTop = messagesDiv.scrollHeight;

              try {
                const context = {
                  projectId: selectedProjectId,
                  projectName: projects.find(p => p.id === selectedProjectId)?.name || '',
                  drawingName: drawings.find(d => d.urn === selectedDrawingUrn)?.name || '',
                  hasRuleResult: document.getElementById('ruleResult') !== null
                };

                const res = await fetch('/api/ai/chat', {
                  method: 'POST',
                  headers: { 'Content-Type': 'application/json' },
                  body: JSON.stringify({ message, context })
                });
                const text = await res.text();
                if (!res.ok) {
                  throw new Error(text || 'Failed to get AI response');
                }

                const data = JSON.parse(text);
                loadingMsg.remove();
                const aiMsg = document.createElement('div');
                aiMsg.className = 'ai-message assistant';
                aiMsg.textContent = data.response || 'Sorry, I could not generate a response.';
                messagesDiv.appendChild(aiMsg);
                messagesDiv.scrollTop = messagesDiv.scrollHeight;
              } catch (e) {
                loadingMsg.remove();
                const errorMsg = document.createElement('div');
                errorMsg.className = 'ai-message assistant';
                errorMsg.textContent = 'Error: ' + e.toString();
                messagesDiv.appendChild(errorMsg);
                messagesDiv.scrollTop = messagesDiv.scrollHeight;
              } finally {
                sendBtn.disabled = false;
              }
            }

            document.addEventListener('DOMContentLoaded', () => {
              const input = document.getElementById('aiChatInput');
              if (input) {
                input.addEventListener('keypress', (e) => {
                  if (e.key === 'Enter' && !e.shiftKey) {
                    e.preventDefault();
                    sendChatMessage();
                  }
                });
              }
            });
          </script>
          <!-- AI Assistant Chat UI -->
          <button class="ai-chat-btn" onclick="toggleChat()" title="AI Assistant">💬</button>
          <div id="aiChatPanel" class="ai-chat-panel">
            <div class="ai-chat-header">
              <div class="ai-chat-title">
                <span>🤖</span>
                <span>AI Assistant</span>
              </div>
              <button class="ai-chat-close" onclick="toggleChat()">×</button>
            </div>
            <div id="aiChatMessages" class="ai-chat-messages">
              <div class="ai-message assistant">
                Hello! I'm your AI assistant for Autodesk Construction Cloud. I can help you understand your projects, drawings, rule check results, and provide recommendations. I can also create ACC Issues for problems found in your drawings. Just ask me to "create an issue" or "file an issue" and I'll help you create it. Note: Issue creation requires proper ACC permissions - if you get an error, check your integration settings in ACC. How can I assist you?
              </div>
            </div>
            <div class="ai-chat-input-area">
              <input id="aiChatInput" class="ai-chat-input" type="text" placeholder="Ask me anything about your project..." />
              <button id="aiChatSend" class="ai-chat-send" onclick="sendChatMessage()">Send</button>
            </div>
          </div>
        </body>
        </html>
    """;

    return Results.Content(html, "text/html");
});

// Step 3: use Data Management Project API to list projects for the given account (hub)
app.MapGet("/projects", async () =>
{
    if (string.IsNullOrEmpty(latestAccessToken))
        return Results.Content("Not authenticated. Go to / first and login.", "text/plain");

    using var client = new HttpClient();
    client.DefaultRequestHeaders.Authorization =
        new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", latestAccessToken);

    var hubId = $"b.{accountId}";
    var projectsResp = await client.GetAsync($"https://developer.api.autodesk.com/project/v1/hubs/{hubId}/projects");
    var projectsBody = await projectsResp.Content.ReadAsStringAsync();

    if (!projectsResp.IsSuccessStatusCode)
        return Results.Content($"Projects request failed: {projectsResp.StatusCode}\n{projectsBody}", "text/plain");

    // Return raw JSON from APS
    return Results.Content(projectsBody, "application/json");
});

// Top-level folders for a given project
app.MapGet("/projects/{projectId}/topfolders", async (string projectId) =>
{
    if (string.IsNullOrEmpty(latestAccessToken))
        return Results.Content("Not authenticated. Go to / first and login.", "text/plain");

    using var client = new HttpClient();
    client.DefaultRequestHeaders.Authorization =
        new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", latestAccessToken);

    var hubId = $"b.{accountId}";
    var resp = await client.GetAsync($"https://developer.api.autodesk.com/project/v1/hubs/{hubId}/projects/{projectId}/topFolders");
    var body = await resp.Content.ReadAsStringAsync();

    if (!resp.IsSuccessStatusCode)
        return Results.Content($"TopFolders request failed: {resp.StatusCode}\n{body}", "text/plain");

    return Results.Content(body, "application/json");
});

// List DWG drawings in a project (recursive through folders)
app.MapGet("/api/projects/{projectId}/drawings", async (string projectId) =>
{
    if (string.IsNullOrEmpty(latestAccessToken))
        return Results.Content("Not authenticated. Go to / first and login.", "text/plain");

    using var client = new HttpClient();
    client.DefaultRequestHeaders.Authorization =
        new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", latestAccessToken);

    var hubId = $"b.{accountId}";
    var drawings = new List<object>();

    // 1) get top folders
    var topResp = await client.GetAsync($"https://developer.api.autodesk.com/project/v1/hubs/{hubId}/projects/{projectId}/topFolders");
    var topBody = await topResp.Content.ReadAsStringAsync();
    if (!topResp.IsSuccessStatusCode)
        return Results.Content($"TopFolders request failed: {topResp.StatusCode}\n{topBody}", "text/plain");

    using var topDoc = JsonDocument.Parse(topBody);
    if (!topDoc.RootElement.TryGetProperty("data", out var topArray) || topArray.ValueKind != JsonValueKind.Array)
        return Results.Content("Unexpected topFolders response.", "text/plain");

    var foldersQueue = new Queue<string>();
    foreach (var folder in topArray.EnumerateArray())
    {
        var folderId = folder.GetProperty("id").GetString();
        if (!string.IsNullOrEmpty(folderId))
            foldersQueue.Enqueue(folderId);
    }

    while (foldersQueue.TryDequeue(out var folderId))
    {
        string? next = $"https://developer.api.autodesk.com/data/v1/projects/{projectId}/folders/{folderId}/contents?page[limit]=200";

        while (!string.IsNullOrEmpty(next))
        {
            var contentsResp = await client.GetAsync(next);
            var contentsBody = await contentsResp.Content.ReadAsStringAsync();
            if (!contentsResp.IsSuccessStatusCode)
                break; // skip this branch on failure

            using var cDoc = JsonDocument.Parse(contentsBody);
            if (!cDoc.RootElement.TryGetProperty("data", out var cArray) || cArray.ValueKind != JsonValueKind.Array)
                break;

            foreach (var item in cArray.EnumerateArray())
            {
                var type = item.GetProperty("type").GetString() ?? "";
                if (type.Contains("folders"))
                {
                    var childId = item.GetProperty("id").GetString();
                    if (!string.IsNullOrEmpty(childId))
                        foldersQueue.Enqueue(childId);
                    continue;
                }

                if (type.Contains("items"))
                {
                    var name = item.GetProperty("attributes").GetProperty("displayName").GetString() ?? "";
                    if (!name.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string? urn = null;
                    string? storageUrn = null;
                    string? itemId = item.GetProperty("id").GetString();

                    if (item.TryGetProperty("relationships", out var rel))
                    {
                        if (rel.TryGetProperty("derivatives", out var der) &&
                            der.TryGetProperty("data", out var dData) &&
                            dData.TryGetProperty("id", out var idProp))
                        {
                            urn = idProp.GetString();
                        }

                        if (rel.TryGetProperty("storage", out var stor) &&
                            stor.TryGetProperty("data", out var sData) &&
                            sData.TryGetProperty("id", out var sId))
                        {
                            storageUrn = sId.GetString();
                        }
                    }

                    // Fallback: fetch tip version to get storage URN
                    if (string.IsNullOrEmpty(storageUrn) && !string.IsNullOrEmpty(itemId))
                    {
                        var versionsResp = await client.GetAsync($"https://developer.api.autodesk.com/data/v1/projects/{projectId}/items/{itemId}/versions");
                        var versionsBody = await versionsResp.Content.ReadAsStringAsync();
                        if (versionsResp.IsSuccessStatusCode)
                        {
                            try
                            {
                                using var vDoc = JsonDocument.Parse(versionsBody);
                                if (vDoc.RootElement.TryGetProperty("data", out var vArr) && vArr.ValueKind == JsonValueKind.Array)
                                {
                                    var firstVer = vArr.EnumerateArray().FirstOrDefault();
                                    if (firstVer.ValueKind != JsonValueKind.Undefined &&
                                        firstVer.TryGetProperty("relationships", out var vRel) &&
                                        vRel.TryGetProperty("storage", out var vStor) &&
                                        vStor.TryGetProperty("data", out var vsData) &&
                                        vsData.TryGetProperty("id", out var vsId))
                                    {
                                        storageUrn = vsId.GetString();
                                    }
                                    // also try derivatives from version if urn missing
                                    if (string.IsNullOrEmpty(urn) &&
                                        firstVer.TryGetProperty("relationships", out var vRel2) &&
                                        vRel2.TryGetProperty("derivatives", out var vDer) &&
                                        vDer.TryGetProperty("data", out var vdData) &&
                                        vdData.TryGetProperty("id", out var vdId))
                                    {
                                        urn = vdId.GetString();
                                    }
                                }
                            }
                            catch { /* ignore parse errors */ }
                        }
                    }

                    drawings.Add(new
                    {
                        id = itemId,
                        name,
                        urn,
                        storageUrn
                    });
                }
            }

            // pagination
            next = null;
            if (cDoc.RootElement.TryGetProperty("links", out var links) &&
                links.TryGetProperty("next", out var nextEl) &&
                nextEl.TryGetProperty("href", out var hrefEl) &&
                hrefEl.ValueKind == JsonValueKind.String)
            {
                next = hrefEl.GetString();
            }
        }
    }

    var json = JsonSerializer.Serialize(drawings, new JsonSerializerOptions { WriteIndented = true });
    return Results.Content(json, "application/json");
});

// Trigger translation for a DWG (using storage URN) to generate derivatives
app.MapPost("/api/projects/{projectId}/drawings/{itemId}/translate", async (string projectId, string itemId, HttpContext http) =>
{
    if (string.IsNullOrEmpty(latestAccessToken))
        return Results.Content("Not authenticated. Go to / first and login.", "text/plain");

    using var reader = new StreamReader(http.Request.Body);
    var body = await reader.ReadToEndAsync();
    if (string.IsNullOrWhiteSpace(body))
        return Results.BadRequest("Missing body");

    string? storageUrn = null;
    try
    {
        var doc = JsonDocument.Parse(body);
        storageUrn = doc.RootElement.TryGetProperty("storageUrn", out var s) ? s.GetString() : null;
    }
    catch
    {
        return Results.BadRequest("Invalid JSON");
    }

    if (string.IsNullOrEmpty(storageUrn))
        return Results.BadRequest("Missing storageUrn");

    // Encode the storage URN to base64 for model derivative
    var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(storageUrn));

    using var client = new HttpClient();
    client.DefaultRequestHeaders.Authorization =
        new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", latestAccessToken);

    var job = new
    {
        input = new { urn = encoded },
        output = new
        {
            formats = new[]
            {
                new { type = "svf", views = new[] { "2d" } }
            }
        }
    };

    var jobJson = JsonSerializer.Serialize(job);
    var resp = await client.PostAsync("https://developer.api.autodesk.com/modelderivative/v2/designdata/job",
        new StringContent(jobJson, System.Text.Encoding.UTF8, "application/json"));
    var respBody = await resp.Content.ReadAsStringAsync();

    if (!resp.IsSuccessStatusCode)
        return Results.Content($"Translation failed: {resp.StatusCode}\n{respBody}", "text/plain");

    return Results.Content(respBody, "application/json");
});

// List metadata (viewables) for a drawing URN (so we can pick GUIDs)
app.MapGet("/api/drawings/{encodedUrn}/metadata", async (string encodedUrn) =>
{
    if (string.IsNullOrEmpty(latestAccessToken))
        return Results.Content("Not authenticated. Go to / first and login.", "text/plain");

    using var client = new HttpClient();
    client.DefaultRequestHeaders.Authorization =
        new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", latestAccessToken);

    var metaResp = await client.GetAsync($"https://developer.api.autodesk.com/modelderivative/v2/designdata/{encodedUrn}/metadata");
    var metaBody = await metaResp.Content.ReadAsStringAsync();

    if (!metaResp.IsSuccessStatusCode)
        return Results.Content($"Metadata request failed: {metaResp.StatusCode}\n{metaBody}", "text/plain");

    return Results.Content(metaBody, "application/json");
});

// Fetch properties for a viewable (metadata -> properties)
app.MapGet("/api/drawings/{encodedUrn}/{guid}/properties", async (string encodedUrn, string guid) =>
{
    if (string.IsNullOrEmpty(latestAccessToken))
        return Results.Content("Not authenticated. Go to / first and login.", "text/plain");

    using var client = new HttpClient();
    client.DefaultRequestHeaders.Authorization =
        new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", latestAccessToken);

    var propsResp = await client.GetAsync($"https://developer.api.autodesk.com/modelderivative/v2/designdata/{encodedUrn}/metadata/{guid}/properties");
    var propsBody = await propsResp.Content.ReadAsStringAsync();

    if (!propsResp.IsSuccessStatusCode)
        return Results.Content($"Properties request failed: {propsResp.StatusCode}\n{propsBody}", "text/plain");

    return Results.Content(propsBody, "application/json");
});

// Get access token for viewer (returns the current OAuth token)
app.MapGet("/api/viewer-token", () =>
{
    if (string.IsNullOrEmpty(latestAccessToken))
        return Results.Content("Not authenticated. Go to / first and login.", "text/plain");

    return Results.Content(JsonSerializer.Serialize(new { token = latestAccessToken }), "application/json");
});

// Analyze door rules: width threshold + naming regex
// POST body: { "doors": [ { "id": "...", "name": "...", "width": 0.0 } ], "widthMin": 915, "namePattern": "^D-\\d+$" }
app.MapPost("/api/analyze", async (HttpContext http) =>
{
    using var reader = new StreamReader(http.Request.Body);
    var body = await reader.ReadToEndAsync();
    if (string.IsNullOrWhiteSpace(body))
        return Results.BadRequest("Missing body");

    JsonDocument doc;
    try { doc = JsonDocument.Parse(body); }
    catch { return Results.BadRequest("Invalid JSON"); }

    using (doc)
    {
        var root = doc.RootElement;
        var widthMin = root.TryGetProperty("widthMin", out var w) && w.ValueKind == JsonValueKind.Number ? w.GetDouble() : 915.0;
        var namePattern = root.TryGetProperty("namePattern", out var np) && np.ValueKind == JsonValueKind.String ? np.GetString() ?? "^D-\\d+$" : "^D-\\d+$";
        var regex = new Regex(namePattern, RegexOptions.IgnoreCase);

        if (!root.TryGetProperty("doors", out var doorsEl) || doorsEl.ValueKind != JsonValueKind.Array)
            return Results.BadRequest("Expected 'doors' array.");

        var findings = new List<object>();

        foreach (var d in doorsEl.EnumerateArray())
        {
            var id = d.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
            var name = d.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
            var width = d.TryGetProperty("width", out var wEl) && wEl.ValueKind == JsonValueKind.Number ? wEl.GetDouble() : 0.0;

            // Rule: width
            if (width > 0 && width < widthMin)
            {
                findings.Add(new
                {
                    id,
                    rule = "door-width",
                    severity = "high",
                    message = $"Door width {width}mm is below minimum {widthMin}mm.",
                    recommendation = "Increase door width to meet clearance requirements."
                });
            }

            // Rule: naming regex
            if (!string.IsNullOrEmpty(name) && !regex.IsMatch(name))
            {
                findings.Add(new
                {
                    id,
                    rule = "door-name-pattern",
                    severity = "medium",
                    message = $"Door name '{name}' does not match pattern '{namePattern}'.",
                    recommendation = "Rename door to follow the required naming convention."
                });
            }
        }

        return Results.Content(JsonSerializer.Serialize(new { findings }, new JsonSerializerOptions { WriteIndented = true }), "application/json");
    }
});

// Summarize objects (AEC vs non-AEC) from properties payload
// POST body: raw properties JSON from model derivative /properties endpoint
app.MapPost("/api/drawings/summarize", async (HttpContext http) =>
{
    using var reader = new StreamReader(http.Request.Body);
    var body = await reader.ReadToEndAsync();
    if (string.IsNullOrWhiteSpace(body))
        return Results.BadRequest("Missing body");

    JsonDocument doc;
    try { doc = JsonDocument.Parse(body); }
    catch { return Results.BadRequest("Invalid JSON"); }

    var aecCats = new[] { "wall", "walls", "door", "doors", "window", "windows", "stair", "stairs", "floor", "floors", "slab", "slabs", "column", "beam", "room", "space" };

    var aecItems = new List<object>();
    var nonAecItems = new List<object>();

    if (doc.RootElement.TryGetProperty("data", out var data) &&
        data.TryGetProperty("collection", out var coll) &&
        coll.ValueKind == JsonValueKind.Array)
    {
        foreach (var item in coll.EnumerateArray())
        {
            var objectId = item.TryGetProperty("objectid", out var oid) ? oid.GetInt32() : 0;
            string name = "";
            string cat = "";
            string typeName = "";

            if (item.TryGetProperty("name", out var nEl) && nEl.ValueKind == JsonValueKind.String)
                name = nEl.GetString() ?? "";

            if (item.TryGetProperty("properties", out var props))
            {
                // try common buckets
                if (props.TryGetProperty("Item", out var itemProps))
                {
                    if (itemProps.TryGetProperty("Category", out var cEl) && cEl.ValueKind == JsonValueKind.String)
                        cat = cEl.GetString() ?? "";
                    if (itemProps.TryGetProperty("Type", out var tEl) && tEl.ValueKind == JsonValueKind.String)
                        typeName = tEl.GetString() ?? "";
                }
                if (string.IsNullOrEmpty(cat) && props.TryGetProperty("AEC", out var aecProps))
                {
                    if (aecProps.TryGetProperty("Category", out var cEl) && cEl.ValueKind == JsonValueKind.String)
                        cat = cEl.GetString() ?? "";
                }
                if (string.IsNullOrEmpty(cat) && props.TryGetProperty("category", out var cLower) && cLower.ValueKind == JsonValueKind.String)
                    cat = cLower.GetString() ?? "";
            }

            var catKey = (cat ?? "").ToLowerInvariant();
            var typeKey = (typeName ?? "").ToLowerInvariant();
            var nameKey = (name ?? "").ToLowerInvariant();

            bool isAec = aecCats.Any(ac =>
                catKey.Contains(ac) ||
                typeKey.Contains(ac) ||
                nameKey.Contains(ac));

            var target = isAec ? aecItems : nonAecItems;
            target.Add(new
            {
                objectId,
                name,
                category = cat,
                type = typeName
            });
        }
    }

    var result = new
    {
        aec = new { total = aecItems.Count, items = aecItems },
        nonAec = new { total = nonAecItems.Count, items = nonAecItems }
    };

    return Results.Content(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }), "application/json");
});

// Generate QA Report with full object details
app.MapPost("/api/qa-report", async (HttpContext http) =>
{
    using var reader = new StreamReader(http.Request.Body);
    var body = await reader.ReadToEndAsync();
    if (string.IsNullOrWhiteSpace(body))
        return Results.BadRequest("Missing body");

    JsonDocument? doc = null;
    try { doc = JsonDocument.Parse(body); }
    catch { return Results.BadRequest("Invalid JSON"); }

    string? propertiesJson = null;
    string? drawingName = null;
    string? projectName = null;

    using (doc)
    {
        var root = doc.RootElement;
        propertiesJson = root.TryGetProperty("properties", out var props) ? props.GetString() : null;
        drawingName = root.TryGetProperty("drawingName", out var dn) ? dn.GetString() : null;
        projectName = root.TryGetProperty("projectName", out var pn) ? pn.GetString() : null;
    }

    if (string.IsNullOrWhiteSpace(propertiesJson))
        return Results.BadRequest("Missing properties data");

    JsonDocument? propsDoc = null;
    try { propsDoc = JsonDocument.Parse(propertiesJson); }
    catch { return Results.BadRequest("Invalid properties JSON"); }

    var aecCats = new[] { "wall", "walls", "door", "doors", "window", "windows", "stair", "stairs", "floor", "floors", "slab", "slabs", "column", "beam", "room", "space", "aec_wall", "aec_door", "aec_window" };

    var aecObjects = new List<object>();
    var otherObjects = new List<object>();

    using (propsDoc)
    {
        if (propsDoc.RootElement.TryGetProperty("data", out var data) &&
            data.TryGetProperty("collection", out var coll) &&
            coll.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in coll.EnumerateArray())
            {
                var name = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var objectId = item.TryGetProperty("objectid", out var oid) ? oid.GetInt64() : 0;

                // Extract category
                string? category = null;
                string? typeName = null;
                var props = item.TryGetProperty("properties", out var propsEl) ? propsEl : default;

                if (props.ValueKind == JsonValueKind.Object)
                {
                    foreach (var bucket in props.EnumerateObject())
                    {
                        if (bucket.Value.ValueKind == JsonValueKind.Object)
                        {
                            if (bucket.Value.TryGetProperty("Category", out var cat))
                                category = cat.GetString();
                            else if (bucket.Value.TryGetProperty("category", out var cat2))
                                category = cat2.GetString();

                            if (bucket.Value.TryGetProperty("Type", out var type))
                                typeName = type.GetString();
                            else if (bucket.Value.TryGetProperty("type", out var type2))
                                typeName = type2.GetString();
                        }
                    }
                }

                var catLower = (category ?? "").ToLowerInvariant();
                var isAec = aecCats.Any(c => catLower.Contains(c)) || name.ToLowerInvariant().Contains("wall") || name.ToLowerInvariant().Contains("door");

                // Extract all properties
                var allProperties = new Dictionary<string, object?>();
                if (props.ValueKind == JsonValueKind.Object)
                {
                    foreach (var bucket in props.EnumerateObject())
                    {
                        if (bucket.Value.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var prop in bucket.Value.EnumerateObject())
                            {
                                var key = $"{bucket.Name}.{prop.Name}";
                                if (prop.Value.ValueKind == JsonValueKind.String)
                                    allProperties[key] = prop.Value.GetString();
                                else if (prop.Value.ValueKind == JsonValueKind.Number)
                                    allProperties[key] = prop.Value.GetDouble();
                                else if (prop.Value.ValueKind == JsonValueKind.True || prop.Value.ValueKind == JsonValueKind.False)
                                    allProperties[key] = prop.Value.GetBoolean();
                                else if (prop.Value.ValueKind == JsonValueKind.Null)
                                    allProperties[key] = null;
                                else
                                    allProperties[key] = prop.Value.ToString();
                            }
                        }
                    }
                }

                var obj = new
                {
                    id = objectId,
                    name,
                    category = category ?? "Unknown",
                    type = typeName ?? "Unknown",
                    properties = allProperties
                };

                if (isAec)
                    aecObjects.Add(obj);
                else
                    otherObjects.Add(obj);
            }
        }
    }

    var report = new
    {
        projectName,
        drawingName,
        generatedAt = DateTime.UtcNow.ToString("O"),
        stats = new
        {
            totalObjects = aecObjects.Count + otherObjects.Count,
            aecObjects = aecObjects.Count,
            otherObjects = otherObjects.Count
        },
        aecObjects,
        otherObjects
    };

    return Results.Content(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), "application/json");
});

// AI Assistant Chat endpoint
app.MapPost("/api/ai/chat", async (HttpContext http) =>
{
    using var reader = new StreamReader(http.Request.Body);
    var body = await reader.ReadToEndAsync();
    if (string.IsNullOrWhiteSpace(body))
        return Results.BadRequest("Missing body");

    JsonDocument? doc = null;
    try { doc = JsonDocument.Parse(body); }
    catch { return Results.BadRequest("Invalid JSON"); }

    string? userMessage = null;
    string? projectName = null;
    string? projectId = null;
    string? drawingName = null;
    bool hasRuleResult = false;

    using (doc)
    {
        var root = doc.RootElement;
        userMessage = root.TryGetProperty("message", out var msg) ? msg.GetString() : null;
        if (root.TryGetProperty("context", out var ctx))
        {
            projectName = ctx.TryGetProperty("projectName", out var pn) ? pn.GetString() : null;
            projectId = ctx.TryGetProperty("projectId", out var pid) ? pid.GetString() : null;
            drawingName = ctx.TryGetProperty("drawingName", out var dn) ? dn.GetString() : null;
            hasRuleResult = ctx.TryGetProperty("hasRuleResult", out var hr) && hr.GetBoolean();
        }
    }

    if (string.IsNullOrWhiteSpace(userMessage))
        return Results.BadRequest("Missing message");

    // Check if user wants to create an issue
    var msgLower = userMessage.ToLowerInvariant();
    var wantsToCreateIssue = msgLower.Contains("create issue") || msgLower.Contains("file issue") ||
                             msgLower.Contains("report issue") || msgLower.Contains("log issue") ||
                             msgLower.Contains("add issue") || (msgLower.Contains("issue") && 
                             (msgLower.Contains("create") || msgLower.Contains("make") || msgLower.Contains("add")));

    if (wantsToCreateIssue && !string.IsNullOrEmpty(projectId))
    {
        // Try to extract issue details from the message using AI or simple parsing
        var issueResult = await HandleIssueCreation(userMessage, projectId, projectName, drawingName, hasRuleResult, latestAccessToken);
        if (issueResult != null)
            return Results.Content(JsonSerializer.Serialize(issueResult, new JsonSerializerOptions { WriteIndented = true }), "application/json");
    }

    // Get AI API key from environment (OpenAI-compatible)
    var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
    if (string.IsNullOrEmpty(apiKey))
    {
        // Fallback: return a simple rule-based response if no API key
        var simpleResponse = GenerateSimpleResponse(userMessage, projectName, drawingName, hasRuleResult);
        return Results.Content(JsonSerializer.Serialize(new { response = simpleResponse }, new JsonSerializerOptions { WriteIndented = true }), "application/json");
    }

    // Build context-aware system prompt
    var systemPrompt = "You are an AI assistant for Autodesk Construction Cloud (ACC). " +
        "You help users understand their construction projects, analyze drawings, interpret rule check results, and provide recommendations. " +
        "Be concise, technical but accessible, and focus on actionable advice.";

    var contextInfo = "";
    if (!string.IsNullOrEmpty(projectName))
        contextInfo += $"Current project: {projectName}. ";
    if (!string.IsNullOrEmpty(drawingName))
        contextInfo += $"Current drawing: {drawingName}. ";
    if (hasRuleResult)
        contextInfo += "A rule check has been performed on the current drawing. ";

    var messages = new List<object>
    {
        new { role = "system", content = systemPrompt },
        new { role = "user", content = contextInfo + userMessage }
    };

    // Call OpenAI-compatible API
    using var client = new HttpClient();
    client.DefaultRequestHeaders.Authorization =
        new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

    var requestBody = new
    {
        model = "gpt-3.5-turbo",
        messages = messages,
        max_tokens = 500,
        temperature = 0.7
    };

    var requestJson = JsonSerializer.Serialize(requestBody);
    var response = await client.PostAsync("https://api.openai.com/v1/chat/completions",
        new StringContent(requestJson, System.Text.Encoding.UTF8, "application/json"));

    var responseBody = await response.Content.ReadAsStringAsync();

    if (!response.IsSuccessStatusCode)
    {
        // Fallback to simple response on API error
        var fallback = GenerateSimpleResponse(userMessage, projectName, drawingName, hasRuleResult);
        return Results.Content(JsonSerializer.Serialize(new { response = fallback }, new JsonSerializerOptions { WriteIndented = true }), "application/json");
    }

    try
    {
        var respDoc = JsonDocument.Parse(responseBody);
        var aiResponse = respDoc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? "Sorry, I could not generate a response.";

        return Results.Content(JsonSerializer.Serialize(new { response = aiResponse }, new JsonSerializerOptions { WriteIndented = true }), "application/json");
    }
    catch
    {
        var fallback = GenerateSimpleResponse(userMessage, projectName, drawingName, hasRuleResult);
        return Results.Content(JsonSerializer.Serialize(new { response = fallback }, new JsonSerializerOptions { WriteIndented = true }), "application/json");
    }
});

static async Task<object?> HandleIssueCreation(string userMessage, string projectId, string? projectName, string? drawingName, bool hasRuleResult, string? accessToken)
{
    if (string.IsNullOrEmpty(accessToken))
        return new { response = "❌ Not authenticated. Please sign in first.", issueCreated = false };

    // Try to extract issue title and description from the message
    var title = ExtractIssueTitle(userMessage);
    var description = ExtractIssueDescription(userMessage, projectName, drawingName, hasRuleResult);

    // Check permissions first by trying to get issue types
    string? issueTypeId = null;
    bool hasPermission = false;
    try
    {
        using var client = new HttpClient();
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);

        var typesResp = await client.GetAsync($"https://developer.api.autodesk.com/construction/issues/v1/projects/{projectId}/issue-types");
        if (typesResp.IsSuccessStatusCode)
        {
            hasPermission = true;
            var typesBody = await typesResp.Content.ReadAsStringAsync();
            using var typesDoc = JsonDocument.Parse(typesBody);
            if (typesDoc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0)
            {
                // Use the first available issue type
                issueTypeId = data[0].TryGetProperty("id", out var id) ? id.GetString() : null;
            }
        }
        else
        {
            // Permission check failed
            var errorBody = await typesResp.Content.ReadAsStringAsync();
            return new
            {
                response = $"❌ Cannot create issues: Missing permissions\n\n" +
                          $"The Issues API returned: {typesResp.StatusCode}\n\n" +
                          $"**To enable issue creation, you need to:**\n" +
                          $"1. Ensure your APS app is registered as a custom integration in ACC\n" +
                          $"2. In ACC, go to Account Admin → Custom Integrations\n" +
                          $"3. Select your app and ensure it has 'Issues' permissions enabled\n" +
                          $"4. Make sure you (the logged-in user) have permission to create issues in this project\n" +
                          $"5. The project must have Issues module enabled\n\n" +
                          $"**Note:** Issue creation requires specific ACC permissions that may not be available through standard APS OAuth scopes.\n" +
                          $"You may need to configure the integration in ACC with explicit Issues API access.",
                issueCreated = false,
                hasPermission = false
            };
        }
    }
    catch (Exception ex)
    {
        return new
        {
            response = $"❌ Error checking permissions: {ex.Message}\n\n" +
                      $"Unable to verify if you have permission to create issues. Please check your ACC integration settings.",
            issueCreated = false,
            hasPermission = false
        };
    }

    if (!hasPermission)
    {
        return new
        {
            response = "❌ You don't have permission to create issues in this project. Please contact your ACC administrator.",
            issueCreated = false,
            hasPermission = false
        };
    }

    // Create the issue
    try
    {
        using var client = new HttpClient();
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);

        var issuePayload = new Dictionary<string, object?>
        {
            ["title"] = title,
            ["description"] = description,
            ["status"] = "open"
        };

        if (!string.IsNullOrEmpty(issueTypeId))
            issuePayload["issue_type_id"] = issueTypeId;

        var payloadJson = JsonSerializer.Serialize(issuePayload);
        var response = await client.PostAsync(
            $"https://developer.api.autodesk.com/construction/issues/v1/projects/{projectId}/issues",
            new StringContent(payloadJson, System.Text.Encoding.UTF8, "application/json"));

        var responseBody = await response.Content.ReadAsStringAsync();

        if (response.IsSuccessStatusCode)
        {
            using var respDoc = JsonDocument.Parse(responseBody);
            var issueId = respDoc.RootElement.TryGetProperty("data", out var data) &&
                         data.TryGetProperty("id", out var id) ? id.GetString() : "unknown";

            return new
            {
                response = $"✅ Issue created successfully!\n\n" +
                          $"**Title:** {title}\n" +
                          $"**Description:** {description}\n" +
                          $"**Issue ID:** {issueId}\n\n" +
                          $"The issue has been added to your ACC project and can be viewed in the Issues module.",
                issueCreated = true,
                issueId
            };
        }
        else
        {
            // Parse error to provide better guidance
            string errorGuidance = "";
            try
            {
                using var errorDoc = JsonDocument.Parse(responseBody);
                if (errorDoc.RootElement.TryGetProperty("errorCode", out var errorCode))
                {
                    var code = errorCode.GetString();
                    if (code == "AUTH-010")
                    {
                        errorGuidance = "\n\n**AUTH-010 Error: Token does not have privilege**\n\n" +
                                      "This means your OAuth token doesn't have permission to use the Issues API.\n\n" +
                                      "**Solutions:**\n" +
                                      "1. **Check ACC Integration Settings:**\n" +
                                      "   - Go to ACC → Account Admin → Custom Integrations\n" +
                                      "   - Find your APS app integration\n" +
                                      "   - Ensure it has 'Issues' or 'Issues API' permissions enabled\n\n" +
                                      "2. **Check User Permissions:**\n" +
                                      "   - You must be a Project Admin or have 'Create Issues' permission\n" +
                                      "   - The project must have the Issues module enabled\n\n" +
                                      "3. **Re-authenticate:**\n" +
                                      "   - Sign out and sign in again to get a fresh token with updated permissions\n\n" +
                                      "**Note:** The Issues API requires specific ACC-level permissions that are configured in the ACC admin panel, not just OAuth scopes.";
                    }
                }
            }
            catch { /* if we can't parse error, use generic message */ }

            return new
            {
                response = $"❌ Failed to create issue: {response.StatusCode}\n\n{responseBody}{errorGuidance}",
                issueCreated = false
            };
        }
    }
    catch (Exception ex)
    {
        return new
        {
            response = $"❌ Error creating issue: {ex.Message}\n\nPlease try again or check your configuration.",
            issueCreated = false
        };
    }
}

static string ExtractIssueTitle(string message)
{
    // Try to extract title from common patterns
    var msgLower = message.ToLowerInvariant();
    
    // Look for "title:" or "for:" patterns
    var titlePatterns = new[] { "title:", "for:", "about:", "regarding:" };
    foreach (var pattern in titlePatterns)
    {
        var idx = message.IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            var title = message.Substring(idx + pattern.Length).Trim();
            var endIdx = title.IndexOfAny(new[] { '\n', '.', ';', ',' });
            if (endIdx > 0) title = title.Substring(0, endIdx);
            if (title.Length > 0 && title.Length <= 200) return title.Trim();
        }
    }

    // If message mentions specific problems, use those
    if (msgLower.Contains("door") && msgLower.Contains("height"))
        return "Door height exceeds wall height";
    if (msgLower.Contains("door") && msgLower.Contains("width"))
        return "Door width below minimum requirement";
    if (msgLower.Contains("rule") && msgLower.Contains("fail"))
        return "Rule check failure in drawing";
    if (msgLower.Contains("drawing") && msgLower.Contains("problem"))
        return "Issue in drawing: " + (message.Length > 50 ? message.Substring(0, 50) + "..." : message);

    // Default: use first sentence or first 100 chars
    var firstSentence = message.Split(new[] { '.', '!', '?', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? message;
    return firstSentence.Length > 200 ? firstSentence.Substring(0, 200) : firstSentence;
}

static string ExtractIssueDescription(string message, string? projectName, string? drawingName, bool hasRuleResult)
{
    var desc = message;
    
    var context = "";
    if (!string.IsNullOrEmpty(projectName))
        context += $"Project: {projectName}. ";
    if (!string.IsNullOrEmpty(drawingName))
        context += $"Drawing: {drawingName}. ";
    if (hasRuleResult)
        context += "This issue is related to a rule check failure. ";

    if (!string.IsNullOrEmpty(context))
        desc = context + "\n\n" + desc;

    // Add helpful context based on message content
    var msgLower = message.ToLowerInvariant();
    if (msgLower.Contains("door") && msgLower.Contains("height"))
    {
        desc += "\n\nRecommended action: Review door and wall heights in the drawing. Ensure all doors are shorter than their host walls.";
    }
    else if (msgLower.Contains("rule") && msgLower.Contains("check"))
    {
        desc += "\n\nRecommended action: Review the rule check results and fix the identified issues in the drawing.";
    }

    return desc.Length > 2000 ? desc.Substring(0, 2000) : desc;
}

static string GenerateSimpleResponse(string message, string? projectName, string? drawingName, bool hasRuleResult)
{
    var msgLower = message.ToLowerInvariant();
    
    if ((msgLower.Contains("create issue") || msgLower.Contains("file issue") || msgLower.Contains("add issue")) &&
        msgLower.Contains("issue"))
    {
        return "To create an issue, please:\n" +
            "1. Make sure you have a project selected\n" +
            "2. Ask me to 'create an issue' and describe the problem\n" +
            "3. I'll extract the details and create it in ACC\n\n" +
            "Example: 'Create an issue for door height problems in the current drawing'\n\n" +
            "**Note:** If you get a permission error (AUTH-010), you need to:\n" +
            "• Ensure your APS app has Issues permissions in ACC (Account Admin → Custom Integrations)\n" +
            "• Have permission to create issues in the project\n" +
            "• Ensure the project has Issues module enabled";
    }
    
    if (msgLower.Contains("rule") || msgLower.Contains("check") || msgLower.Contains("door") || msgLower.Contains("wall"))
    {
        return "The door height rule check verifies that all doors are shorter than the walls they're placed in. " +
            "If a door height is greater than or equal to the wall height, it fails the check. " +
            "This ensures proper clearance and structural integrity. " +
            "To fix failed checks, reduce door heights or increase wall heights in your drawing.";
    }
    
    if (msgLower.Contains("project") || msgLower.Contains("drawing"))
    {
        var info = "";
        if (!string.IsNullOrEmpty(projectName))
            info += $"You're working with project: {projectName}. ";
        if (!string.IsNullOrEmpty(drawingName))
            info += $"Current drawing: {drawingName}. ";
        return info + "You can load drawings, view AEC objects (walls, doors, windows, etc.), and run rule checks to validate your design.";
    }
    
    if (msgLower.Contains("help") || msgLower.Contains("how"))
    {
        return "I can help you with:\n" +
            "• Understanding your ACC projects and drawings\n" +
            "• Explaining rule check results (door height vs wall height)\n" +
            "• Providing recommendations for fixing design issues\n" +
            "• Creating ACC Issues for problems found in drawings\n" +
            "• General questions about Autodesk Construction Cloud\n\n" +
            "Try asking about your current project, drawing analysis, rule checks, or ask me to 'create an issue'!";
    }
    
    return "I'm here to help with your Autodesk Construction Cloud projects. " +
        "You can ask me about your projects, drawings, rule check results, or get recommendations. " +
        "You can also ask me to create issues for problems found in your drawings. " +
        "For AI-powered responses, set the OPENAI_API_KEY environment variable.";
}

// Create ACC Issue endpoint
app.MapPost("/api/issues/create", async (HttpContext http) =>
{
    if (string.IsNullOrEmpty(latestAccessToken))
        return Results.Content("Not authenticated. Go to / first and login.", "text/plain");

    using var reader = new StreamReader(http.Request.Body);
    var body = await reader.ReadToEndAsync();
    if (string.IsNullOrWhiteSpace(body))
        return Results.BadRequest("Missing body");

    JsonDocument? doc = null;
    try { doc = JsonDocument.Parse(body); }
    catch { return Results.BadRequest("Invalid JSON"); }

    string? projectId = null;
    string? title = null;
    string? description = null;
    string? issueTypeId = null;
    string? assignedTo = null;
    string? status = "open";

    using (doc)
    {
        var root = doc.RootElement;
        projectId = root.TryGetProperty("projectId", out var pid) ? pid.GetString() : null;
        title = root.TryGetProperty("title", out var t) ? t.GetString() : null;
        description = root.TryGetProperty("description", out var d) ? d.GetString() : null;
        issueTypeId = root.TryGetProperty("issueTypeId", out var itid) ? itid.GetString() : null;
        assignedTo = root.TryGetProperty("assignedTo", out var at) ? at.GetString() : null;
        status = root.TryGetProperty("status", out var s) ? s.GetString() : status;
    }

    if (string.IsNullOrEmpty(projectId) || string.IsNullOrEmpty(title))
        return Results.BadRequest("Missing required fields: projectId and title");

    using var client = new HttpClient();
    client.DefaultRequestHeaders.Authorization =
        new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", latestAccessToken);

    // Build issue payload
    var issuePayload = new Dictionary<string, object?>
    {
        ["title"] = title,
        ["description"] = description ?? "",
        ["status"] = status
    };

    if (!string.IsNullOrEmpty(issueTypeId))
        issuePayload["issue_type_id"] = issueTypeId;

    if (!string.IsNullOrEmpty(assignedTo))
        issuePayload["assigned_to"] = assignedTo;

    var payloadJson = JsonSerializer.Serialize(issuePayload);
    var response = await client.PostAsync(
        $"https://developer.api.autodesk.com/construction/issues/v1/projects/{projectId}/issues",
        new StringContent(payloadJson, System.Text.Encoding.UTF8, "application/json"));

    var responseBody = await response.Content.ReadAsStringAsync();

    if (!response.IsSuccessStatusCode)
        return Results.Content($"Issue creation failed: {response.StatusCode}\n{responseBody}", "text/plain");

    return Results.Content(responseBody, "application/json");
});

// Get issue types for a project (needed to create issues)
app.MapGet("/api/projects/{projectId}/issue-types", async (string projectId) =>
{
    if (string.IsNullOrEmpty(latestAccessToken))
        return Results.Content("Not authenticated. Go to / first and login.", "text/plain");

    using var client = new HttpClient();
    client.DefaultRequestHeaders.Authorization =
        new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", latestAccessToken);

    var resp = await client.GetAsync($"https://developer.api.autodesk.com/construction/issues/v1/projects/{projectId}/issue-types");
    var body = await resp.Content.ReadAsStringAsync();

    if (!resp.IsSuccessStatusCode)
        return Results.Content($"Issue types request failed: {resp.StatusCode}\n{body}", "text/plain");

    return Results.Content(body, "application/json");
});

app.Run();