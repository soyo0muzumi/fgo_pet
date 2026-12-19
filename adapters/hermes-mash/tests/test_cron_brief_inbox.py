import asyncio
from hashlib import sha256
import json
import sqlite3

import pytest

from hermes_mash.brief import CronBriefInbox, CRON_BRIEF_NAME
from hermes_mash.state import State

JOB="df43139f705a"
RUN="643e4d68cd12419691ca45d8a7c7352b"
ROLE="official.mash.paladin"
STAMP="2026-12-18T20:00:40+09:00"
SOURCE=f'[Cronjob "{CRON_BRIEF_NAME}" output — test wrapper]\n\nVerified public summary.'

@pytest.mark.parametrize("case", ["ok", "queued", "wrong_destination", "wrong_row", "absent", "duplicate", "later_page"])
def test_cron_brief_import_then_reopen(tmp_path, case):
    home=tmp_path/"mash"
    (home/"cron").mkdir(parents=True)
    jobs=home/"cron/jobs.json"
    jobs.write_text(json.dumps({"jobs":[{"id":JOB,"name":CRON_BRIEF_NAME,"enabled":True,
        "deliver":"bot-chat:default" if case=="wrong_destination" else "bot-chat:mash","no_agent":False}]}))
    with sqlite3.connect(home/"cron/executions.db") as db:
        db.execute("CREATE TABLE executions(id TEXT,job_id TEXT,status TEXT,delivery_outcome TEXT,finished_at TEXT,claimed_at TEXT)")
        db.execute("INSERT INTO executions VALUES(?,?,?,?,?,?)",(RUN,JOB,"completed","delivered",STAMP,STAMP))
    receipts=home/"runtime/bot_live_delivery"
    receipts.mkdir(parents=True)
    key=sha256(json.dumps([str(home.resolve()),JOB,RUN,str(home.resolve())],ensure_ascii=False,separators=(",",":")).encode()).hexdigest()
    (receipts/f"{key}.json").write_text(json.dumps({"status":"queued" if case=="queued" else "settled","delivery_id":key,
        "profile_home":str(home.resolve()),"session_id":"native-mash-1","message":SOURCE}))
    class Native:
        async def json(self,method,path):
            assert method=="GET" and path.startswith("/api/sessions/native-mash-1/messages")
            text="not the brief" if case=="wrong_row" else SOURCE
            row={"id":31,"role":"user","content":text}
            if case=="later_page" and not path.endswith("/31") and "before_cursor=" not in path:
                return {"session_id":"native-mash-1","data":[], "pagination":{"next_cursor":"safe+cursor"}}
            if case=="later_page" and not path.endswith("/31"):
                assert "before_cursor=safe%2Bcursor" in path
            return {"session_id":"native-mash-1","data":row if path.endswith("/31") else
                    [] if case=="absent" else [row,row] if case=="duplicate" else [row]}
    async def check():
        state=State(tmp_path/"stage")
        req={"roleId":ROLE,"mainChannelId":"main","letterId":"initial"}
        state.bootstrap(ROLE,"main","initial")
        state.record_turn(req,"sent","ordinary","normal answer",[],"ordinary-mash-1")
        inbox=CronBriefInbox(home,Native())
        result=await inbox.latest(ROLE)
        if case not in {"ok", "later_page"}:
            assert result is None
            return
        assert result.text=="Verified public summary."
        await result.route.verify()
        state.import_cron_brief(result)
        state.import_cron_brief(result)
        rows=state.letter("letter.history.list",req)["items"]
        assert len(rows)==2 and state.active(ROLE,"main","initial")["sessionId"]=="ordinary-mash-1"
        assert all("briefRoute" not in row and "sessionId" not in row for row in rows)
        brief_id=next(x["letterId"] for x in rows if x["letterId"]!="initial")
        selected=dict(req,letterId=brief_id,mode="branch_new")
        loaded=state.letter("letter.history.continue",selected)
        assert loaded["activeLetter"]["letterId"]==brief_id
        state=State(state.root)
        letter=state.active(ROLE,"main",brief_id)
        assert letter["sessionId"]=="native-mash-1" and "context" not in letter
        assert inbox.route(ROLE,letter).message=="31"
        state.letter("letter.history.delete",selected)
        state.import_cron_brief(result)
        assert not any(x["letterId"]==brief_id for x in state.letter("letter.history.list",req)["items"])
    asyncio.run(check())
