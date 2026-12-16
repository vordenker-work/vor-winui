"""Run the .NET client against isolated FastAPI routes with a disposable SQLite DB."""
# /// script
# requires-python = ">=3.12"
# dependencies = ["fastapi==0.136.0", "uvicorn", "sqlalchemy", "PyJWT", "bcrypt==4.1.3", "httpx", "email-validator"]
# ///
import asyncio
import os
from pathlib import Path
import secrets
import socket
import sys
import tempfile

import uvicorn
from sqlalchemy.dialects.postgresql import JSONB
from sqlalchemy.ext.compiler import compiles


@compiles(JSONB, "sqlite")
def json_type(*args, **kwargs):
    return "JSON"


checks = Path(__file__).resolve().parent
sys.path.insert(0, str(checks.parents[1] / "vor-backend-main" / "backend"))
with tempfile.TemporaryDirectory() as directory:
    os.environ.update(
        DATABASE_URL=f"sqlite:///{directory}/test.db",
        JWT_SECRET_KEY=secrets.token_hex(32),
        LLM_BASE_URL="http://127.0.0.1:8080",
        LLM_API_FORMAT="openai",
        SEED_DEMO_JOBS="true",
    )
    import main
    from routers import ai

    if "--mlx" not in sys.argv:
        async def sample_plan(raw_input):
            plan = ai.build_fallback_ai_plan()
            from core.schemas import DayPlan, StudyTask
            plan.weekly_study_plan = [DayPlan(day="Monday", tasks=[
                StudyTask(title="Practise SQL", type="practice", duration_min=45, priority="high")
            ])]
            return plan
        ai.generate_academic_plan = sample_plan

    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        listener.listen()
        host, port = listener.getsockname()
        server = uvicorn.Server(uvicorn.Config(main.app, log_level="warning"))
        async def run():
            task = asyncio.create_task(server.serve(sockets=[listener]))
            try:
                proc = await asyncio.create_subprocess_exec(
                    "dotnet", "run", "--project", str(checks / "Checks.csproj"),
                    "--", f"http://{host}:{port}/api/v1/"
                )
                return await proc.wait()
            finally:
                server.should_exit = True
                await task

        sys.exit(asyncio.run(run()))
