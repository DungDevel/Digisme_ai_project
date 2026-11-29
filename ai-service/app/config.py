"""Config — đọc từ env (docker compose cấp)."""
from pydantic_settings import BaseSettings


class Settings(BaseSettings):
    postgres_dsn: str = "postgresql://ai_reader:ai_reader_pass@localhost:5432/digism_pos"
    pos_api_base: str = "http://localhost:8000"
    internal_token: str
    llm_api_key: str = ""          # LLM API key (OpenAI or compatible provider)
    llm_base_url: str = ""         # LLM Base URL (optional)
    llm_model: str = ""            # LLM Model name
    ai_mock_enabled: bool = False  # Enable mock responses when LLM is not configured
    ocr_engine: str = "llm-vision"  # llm-vision | tesseract

    model_config = {"extra": "ignore"}


settings = Settings()
