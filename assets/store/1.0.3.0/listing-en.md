# Store listing, version 1.0.3.0 (English, en-us)

Checked against the 1.0.3 app. Not claimed anywhere below: image or video generation, CUDA, the upscaler, the relay
access key or use away from home (not available in the Store build yet).

## App name

Portal AI Host

## Short description

Run a local AI model on your own PC and share it with your Portal apps. One click picks the best model for your hardware, downloads it and keeps it ready. Your text stays on your own devices: no account, no cloud, no subscription.

## Description

Portal AI Host gives your PC its own AI model, and lets your other apps use it.

Instead of every app downloading its own model, or sending your text to a cloud service, Portal AI Host keeps one model on your PC and shares it with the apps you allow. Voice Portal and the other Portal apps can then write summaries, minutes and answers with a bigger, better model than they could carry on their own.

Simple to set up
- The first run checks your PC (memory, graphics card, free disk space) and recommends the best model that runs well on it, with a plain explanation.
- One click downloads it. Downloads can be paused and resumed, and every file is checked before it is used.
- Nothing else to install: the engine is built in. No Python, no command line.

See what it is doing
- Home shows whether the model is ready, which app is getting an answer, and how many requests are waiting.
- Bars on the Models page show how much memory and graphics memory the loaded models use, against your limits.
- A health card tells you what needs attention and offers a one-click fix.

Use your home PC from a laptop
- Pair a laptop with your home PC once. Apps on the laptop then use the home PC's AI on your home network, and can fall back to the laptop's own model if you choose.
- "This PC's devices" shows each paired laptop on its own card. Pause it, set daily limits and quiet hours, choose which models it may use, or take back a model it loaded.
- A laptop you trust can keep a second model loaded on your PC. Your own model is never pushed out.
- Gaming mode tells other devices your PC is busy while a game runs, including games in a window.

Private by design
- The model runs on your own PC. Prompts and answers are not saved or logged.
- No account and no sign-in. No analytics. Optional crash reports never include your files or what you type, and you can turn them off.
- Other devices can only use your PC after you pair them.

You stay in control
- An app has to ask before it can use the host, and you decide: allow, deny or decide later. You can remove an app's access at any time.
- The host shows whether an app is verified (its publisher).
- Choose where models are stored and remove models you no longer need. The host only ever deletes files it downloaded itself.
- Start with Windows is optional and off until you turn it on.

Works with your hardware
- Uses your graphics card through Vulkan (AMD, NVIDIA and Intel), and falls back to the processor when there is no suitable GPU.
- Frees memory when the model is idle, or keeps it loaded if you prefer.

For developers
- A standard OpenAI-compatible API on your PC (chat completions with streaming, embeddings and a models list), so existing client libraries work. Every app needs your approval first.

Models are downloaded from their publishers' pages on Hugging Face. Each model has its own licence; the app only offers models whose licences allow commercial use (Apache 2.0 or MIT).

Works best with 16 GB of memory and a graphics card with 8 GB of video memory. Without a suitable graphics card the model runs on the processor, which is slower. Models need 2 to 20 GB of free disk space.

## Features (max 20, 200 characters each)

1. Runs an AI model on your own PC, no cloud needed
2. One model shared by all your Portal apps
3. Recommends the best model for your hardware
4. One-click download with pause, resume and file checks
5. Memory bars show what the loaded models use
6. Use your home PC's AI from a laptop on your home network
7. Per-device cards: pause, daily limits, quiet hours, allowed models
8. Gaming mode: devices are told your PC is busy while you play
9. Uses your graphics card (Vulkan) with automatic CPU fallback
10. No account, no sign-in, no subscription
11. No analytics; crash reports are optional; prompts are never saved
12. Apps must ask first; you allow, deny or remove access
13. Frees memory when idle, or keeps the model loaded
14. "Try it" box to check the model works
15. OpenAI-compatible local API for developers
16. Fair sharing when several apps ask at once
17. Side menu folds away in narrow windows; works with screen readers

## Search terms (7)

1. local AI
2. offline AI
3. private AI
4. LLM
5. AI model
6. language model
7. AI server

## Release notes (What's new in 1.0.3)

- Use your home PC from a laptop: pair once, and apps on the laptop use the home PC's AI on your home network, with an optional fall back to the laptop's own model.
- Devices on this PC: each paired laptop gets its own card. Pause it, set daily limits and quiet hours, choose which models it may use, or take back a model it loaded.
- Two models at once: a laptop you trust can keep a second model loaded on your PC. Your own model is never pushed out.
- See your memory at a glance: bars on the Models page show memory and graphics memory used against your limits.
- Gaming mode works in windowed games.
- Safer device handling: removing a device stops anything it was still asking for, and pairing with a new home PC no longer risks sending an old access token.
- Apps on this PC can hand over large files directly instead of sending them in the request; uploads are removed after a while.
- The Home PC card stays in step when you change several settings quickly.
- Better in narrow windows: the side menu folds away and the reset links in Settings wrap under their headings.
- Clearer for screen readers: the Home health section and buttons on Home and Settings now have names and help text.
- Thank you to everyone who sent feedback.
