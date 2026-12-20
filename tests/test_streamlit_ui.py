"""Streamlit arayüzünün headless duman testi."""

from pathlib import Path

import pytest
from streamlit.testing.v1 import AppTest

APP = str(Path(__file__).resolve().parent.parent / "ui" / "streamlit_app.py")
TABS = ["Genel Bakış & Tanı", "Dünyalar & Oyuncular", "Simülasyon Kalitesi",
        "Modeller & Hata Analizi", "Çalıştır & Yönet"]


@pytest.fixture
def app():
    return AppTest.from_file(APP, default_timeout=120).run()


def test_app_renders_all_tabs_without_exception(app):
    assert not app.exception
    labels = [tab.label for tab in app.tabs]
    for label in TABS:
        assert label in labels
        assert len(app.tabs[labels.index(label)].children) > 0


def test_answer_key_and_validation_split(app):
    if app.toggle:  # dünya verisi yoksa kontrol çizilmez
        app.toggle(key="answer_key").set_value(True).run()
        assert not app.exception
    if any(radio.key == "split_view" for radio in app.radio):
        app.radio(key="split_view").set_value("Doğrulama").run()
        assert not app.exception
