import sys
import os
sys.path.insert(0, os.path.abspath(os.path.dirname(__file__) + "/.."))

from app.services import copilot_queries


def test_current_user():
    with copilot_queries.get_connection() as conn:
        with conn.cursor() as cur:
            cur.execute("SELECT current_user;")
            user = cur.fetchone()[0]
            print(f"CONNECTED AS USER: {user}")
            assert user == "ai_reader"


if __name__ == "__main__":
    test_current_user()
