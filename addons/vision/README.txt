Caption and OCR add-on (personal build only).

Caption: any image-text-to-text model through transformers (for example a Qwen-VL checkpoint), engine "transformers".
OCR: RapidOCR (PP-OCR through onnxruntime), engine "rapidocr", needs no weight files.
Models whose licence is not cleared for the Store stay here: a packaged Host ignores PORTAL_VISION_ADDON.

Install:   .\install-vision-addon.ps1 -Target D:\PortalPrivate\vision-addon -Lock .\requirements.lock.txt
Models:    <Target>\models\<id>\
           caption: the checkpoint folder, then  <venv python> -m portal_vision describe <folder> <id> caption transformers non_commercial
           ocr:     create the folder <Target>\models\ocr-rapid and run describe with engine rapidocr (writes model.json, no files to hash)
Run:       set PORTAL_VISION_ADDON=<Target> and start the Host. GET /host/capabilities then lists vision.caption and vision.ocr as ready.

Protocol: one JSON object per line. Commands: caption, ocr, probe, cancel, unload, quit. Events: ready, result, probe, cancelled, unloaded, error.
The worker opens pictures read-only and writes no files.

Tests: python -I -m unittest discover -s tests   (built-in self-test backend, no torch needed)
