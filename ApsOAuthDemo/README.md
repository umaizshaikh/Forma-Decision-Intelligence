# ACC OAuth Demo (3-legged APS) – C#/.NET 8

This sample shows how to perform Autodesk Construction Cloud (ACC) 3‑legged OAuth with APS, browse projects, list drawings, translate DWGs, inspect objects (AEC vs non‑AEC), and run a simple rule check (doors attached to walls).

## Prerequisites
- .NET 8 SDK
- APS (Forge) app with 3‑legged OAuth:
  - Client ID / Client Secret
  - Callback URL: `http://localhost:8080/callback`
  - Scopes: `data:read account:read` (Issues API works with these scopes when app is configured in ACC)
- ACC account where the APS app is registered as a custom integration

## Quick start
1. Clone or open the repo, then set your client secret in the shell session:
   ```powershell
   $env:APS_CLIENT_SECRET = "<your_client_secret>"
   ```
2. Configure `appsettings.json` if needed (`ClientId`, `CallbackUrl`, `Scopes`, `AccountId`).
3. Run the app:
   ```powershell
   cd ApsOAuthDemo
   dotnet run
   ```
4. Open `http://localhost:8080/` in the browser, click **Sign in with Autodesk**, and approve.

## UI workflow
- **Projects**: Lists projects for the configured ACC account.
- **Folders**: Shows top-level folders for the selected project.
- **Drawings**: Load DWGs (recursive). If a drawing lacks a derivative URN but has storage URN, click **Translate now**; after a minute, click **Load drawings** again.
- **Viewables & Objects**:
  - Select a drawing → loads metadata and picks a 2D viewable GUID.
  - **Load objects** pulls Model Derivative properties, classifies AEC vs non‑AEC, and lists them.
- **Rule check**: For the selected drawing, checks if door heights are less than wall heights. Pass = all doors are shorter than walls; Fail = lists doors where height >= wall height.
- **Generate QA Report**: Click "Generate QA report" to create a comprehensive report with all objects and their properties. The report includes statistics, AEC objects, and other objects with full property details. You can download the report as JSON.
- **Drawing Viewer**: Click "View drawing" to open the Autodesk Viewer and visualize the selected drawing in 2D/3D.
- **AI Assistant**: Click the chat button (💬) in the bottom-right to get AI-powered help with:
  - Understanding projects and drawings
  - Explaining rule check results
  - Getting recommendations for fixing issues
  - **Creating ACC Issues** - Ask the AI to "create an issue" and it will automatically create issues in ACC for problems found
  - General ACC questions

## Key endpoints (server)
- `/projects` – list projects (Data Management Project API)
- `/projects/{projectId}/topfolders` – top folders
- `/api/projects/{projectId}/drawings` – DWGs (recursive, paginated)
- `/api/projects/{projectId}/drawings/{itemId}/translate` – submit translation (SVF 2D) using storage URN
- `/api/drawings/{urn}/metadata` – viewables (GUIDs)
- `/api/drawings/{urn}/{guid}/properties` – properties for a viewable
- `/api/drawings/summarize` – group objects into AEC vs non‑AEC
- `/api/qa-report` – generate comprehensive QA report with all objects and properties (POST with properties JSON)
- `/api/viewer-token` – get access token for Autodesk Viewer
- `/api/analyze` – door width + naming regex (demo rules)
- `/api/ai/chat` – AI assistant chat endpoint (OpenAI-compatible API)
- `/api/issues/create` – create ACC Issues (POST with title, description, projectId)
- `/api/projects/{projectId}/issue-types` – list available issue types for a project

## Notes
- The demo keeps tokens in memory (not production-safe).
- Translation can take 1–2 minutes; re‑load drawings to see new URNs.
- If your DWGs are deeply nested, the recursive listing already walks all folders with pagination.
- **AI Assistant**: For full AI-powered responses, set `OPENAI_API_KEY` environment variable. Without it, the assistant provides simple rule-based responses.
- **Issue Creation**: The AI assistant can create ACC Issues automatically. Just ask it to "create an issue" and describe the problem. It will extract the details and create the issue in your ACC project. 
  
  **Important:** Issue creation requires:
  1. Your APS app registered as a custom integration in ACC
  2. The integration must have "Issues" or "Issues API" permissions enabled (in ACC → Account Admin → Custom Integrations)
  3. You (the logged-in user) must have permission to create issues in the project (Project Admin or appropriate role)
  4. The project must have the Issues module enabled
  
  If you get an AUTH-010 error, check these settings in ACC.

## Extend
- Add more rules (fire rating, egress width, naming schemes).
- Add ACC Issues creation (`issues:write`) to file findings back to ACC.
- Persist tokens/server sessions instead of in-memory storage.

