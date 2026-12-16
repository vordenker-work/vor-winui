# Fieldwork for Windows

A native WPF student client for Career Bridge. The project folder is `vor-winui`;
the UI uses .NET 10 WPF with the Windows Fluent theme. Fieldwork is a working name.

## Give it to a friend

Send **`dist/win-x64/Fieldwork.exe`** to a Windows x64 PC. Run it directly.
The runtime is bundled. The build is unsigned. No Python, .NET SDK, Tailscale or
local model installation is needed on the PC.

- **My week** — select a day, type a task and press Enter. Edit to move it
  or change its duration. Select **Focus**, choose a timer length and press
  **Start**. Only finished sessions add to the weekly total.
- **Roadmap** — sign in or create a student account. Save a major, target role,
  courses and skills, then generate a plan. **Add next 7 days** copies suggested
  sessions into the planner by weekday. Editing a task won't change the AI plan.
- **Opportunities** — search, save roles and turn one into a preparation task.
  Reopen the role from the task editor. Skill mentions are text matches against
  the saved profile. Listings posted by `system` are practice material. For actual
  vacancies, review the information before sending an application. The service
  returns applied job IDs, not a recruiter decision or a CV attachment.

`Ctrl+1/2/3` switches pages, `Ctrl+N` focuses the new task box and `Ctrl+F`
opens vacancy search.

### What stays on the PC

The local planner and each signed-in account have separate workspaces.
Sign out via the profile button to return to the local planner. Tasks, completion,
focus totals and bookmarks stay on this PC. The student profile, generated plan
and applications use `https://fp.vordenker.work/api/v1/`. Cached data and
the remembered token are protected with Windows DPAPI for the current Windows
user under `%LOCALAPPDATA%\Fieldwork`. Sign-out removes the token and retains
the account's encrypted workspace. Passwords aren't saved.

The client fetches the profile again before saving and refuses known stale edits.
It preserves unedited JSON fields such as timetables. The API still lacks atomic
revision checks: avoid simultaneous profile saves from two devices.

### Model host

Windows calls FastAPI's plan generation and status endpoints. On the Mac with
the model and venv, start the inference service from the FP workspace:

```sh
MLX_HOST="$(tailscale ip -4)" bash scripts/start_mlx_server.sh
```

Keep the Mac awake and the process running for generation. The deployed backend
must point at that Tailscale address on port 8080, with `LLM_API_FORMAT=openai`.
The service appends `/v1/chat/completions`. The tested model is
`LiquidAI/LFM3-1.7B-MLX-bf16`. If generation fails, bring the host online
and retry from Roadmap. The planner and saved sessions are independent of MLX.

## Build and verify

From `vor-winui/` with the .NET 10 SDK:

```sh
dotnet publish Fieldwork.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -o dist/win-x64
dotnet run --project Checks/Checks.csproj
```

`win-arm64` is another publish target for Windows on Arm. The core checks run
on macOS too. For integration checks, keep `vor-backend-main` beside this
folder and install `uv`. These run the real routers on loopback against a
disposable SQLite database with a JSONB type adapter, not production PostgreSQL.

```sh
uv run --python 3.12 Checks/integration.py
```

For real generation, start `MLX_HOST=127.0.0.1 bash scripts/start_mlx_server.sh`
from the FP workspace on the Mac. Then run `uv run --python 3.12 Checks/integration.py --mlx`
from `vor-winui/`. Without `--mlx` the test substitutes a small plan.

On Windows, check the published executable opens, create and move a task,
complete it, quit and relaunch offline. Check it survives a sign-in/sign-out
round trip. Check the date strip, timer and role detail at 125% and 150% scaling.
