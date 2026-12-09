"""Decode real in-memory WAVs; isolate recognition model calls at the unit boundary."""
from io import BytesIO
from types import SimpleNamespace
import wave

import numpy as np
import pytest
import speech


def wav(samples):
    buffer = BytesIO()
    with wave.open(buffer, "wb") as audio:
        audio.setnchannels(1)
        audio.setsampwidth(2)
        audio.setframerate(speech.SAMPLE_RATE)
        audio.writeframes(np.full(samples, 8192, dtype="<i2").tobytes())
    return buffer.getvalue()


def test_decode_one_second_mono_wav():
    result = speech.decode_audio(wav(16_000))
    assert result.dtype == np.float32
    assert result.shape == (16_000,)
    assert np.max(np.abs(result)) > 0


def test_decode_at_duration_limit():
    assert len(speech.decode_audio(wav(16_000 * 60))) == 16_000 * 60


def test_decode_above_duration_limit():
    with pytest.raises(ValueError, match="audio_duration_limit"):
        speech.decode_audio(wav(16_000 * 60 + 1))


def test_decode_rejects_garbage():
    with pytest.raises(ValueError, match="invalid_audio"):
        speech.decode_audio(b"not audio at all")


def engine(monkeypatch, samples):
    recognizer = SimpleNamespace(calls=0, stream=SimpleNamespace(result=SimpleNamespace(text="  UNIT TRANSCRIPT  ")))
    recognizer.stream.accept_waveform = lambda rate, data: None
    recognizer.create_stream = lambda: recognizer.stream
    def decode(streams):
        recognizer.calls += 1
        assert streams == [recognizer.stream]
    recognizer.decode_streams = decode
    obj = speech.GipformerEngine.__new__(speech.GipformerEngine)
    obj.name, obj.recognizer = "unit-recognizer", recognizer
    monkeypatch.setattr(speech, "decode_audio", lambda data: samples)
    return obj, recognizer


def test_recognize_silence_skips_model(monkeypatch):
    obj, recognizer = engine(monkeypatch, np.zeros(16_000, dtype=np.float32))
    assert obj.recognize(b"silence") == {"text": "", "duration_ms": 1000, "engine": "unit-recognizer"}
    assert recognizer.calls == 0


def test_recognize_speech_trims_model_text(monkeypatch):
    obj, recognizer = engine(monkeypatch, np.full(24_000, 0.25, dtype=np.float32))
    assert obj.recognize(b"speech") == {"text": "UNIT TRANSCRIPT", "duration_ms": 1500, "engine": "unit-recognizer"}
    assert recognizer.calls == 1


def test_recognize_propagates_decode_error(monkeypatch):
    obj, recognizer = engine(monkeypatch, np.zeros(1, dtype=np.float32))
    def fail(data):
        raise ValueError("invalid_audio")
    monkeypatch.setattr(speech, "decode_audio", fail)
    with pytest.raises(ValueError, match="invalid_audio"):
        obj.recognize(b"corrupt")
    assert recognizer.calls == 0


def test_recognize_propagates_model_error(monkeypatch):
    obj, recognizer = engine(monkeypatch, np.full(16_000, 0.25, dtype=np.float32))
    def fail(streams):
        raise RuntimeError("unit_model_failure")
    recognizer.decode_streams = fail
    with pytest.raises(RuntimeError, match="unit_model_failure"):
        obj.recognize(b"speech")
