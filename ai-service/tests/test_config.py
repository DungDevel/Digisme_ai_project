import os
import pytest
from pydantic import ValidationError
from app.config import Settings

def test_missing_internal_token_raises_validation_error():
    old = os.environ.get("INTERNAL_TOKEN")
    if "INTERNAL_TOKEN" in os.environ:
        del os.environ["INTERNAL_TOKEN"]
    try:
        with pytest.raises(ValidationError):
            Settings(_env_file=None)
    finally:
        if old is not None:
            os.environ["INTERNAL_TOKEN"] = old
        else:
            os.environ["INTERNAL_TOKEN"] = "test-token"
