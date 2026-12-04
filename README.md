# AI Image Generator

A friendly little desktop app for generating AI images — built because I wanted
image generation to be *easy*: I just wanted to pick a model and set it as the 
default, perhaps twiddle a few settings and hit Generate. No forms full of
JSON settings and unknown parameter, no wrestling with API docs.

It's an **AI-generation-first** app: everything centres on getting images out
of the models with minimum fuss. Editing is deliberately limited — once an
image is generated there's a compact toolbox for the usual touch-ups
(annotating, cropping, colour effects, meme-making), but it isn't trying to
be a paint program (see [Editing, kept in its place](#-editing-kept-in-its-place)).

**NOTE:** this is a tool I built for myself. It's just made for how *I* like to
work, and it's not aiming to be a product. But if you have an
[OpenRouter](https://openrouter.ai) account, it makes generating AI images
nicely painless — and you're welcome to build it and try it out.

Want to see it in action? Here's the main image document window (set to 800×600):

[![Main image document window — the heart of the app](https://github.com/nww02/OpenRouter-Image-Generator/blob/master/Image%20Generator/Screenshots/Screenshot_20261113_011210.png?raw=true)](https://github.com/nww02/OpenRouter-Image-Generator/blob/master/Image%20Generator/Screenshots/Screenshot_20261113_011210.png?raw=true)

## What it does

### 🖼️ Generate images from prompts
A multiple-document interface (MDI): every image opens in its own floating
window with its own canvas, prompt box, and generation history. Generate ten
variations of an idea across ten windows if you like — each window works
independently.

### 🤖 Model selection that's actually automatic
The core annoyance this app solves: **choosing a model and setting parameters
is automatic and easy.**

- Browse OpenRouter's full image-model catalogue (60+ models — Seedream, Flux,
  Gemini, GPT-Image, Qwen, and more) with live pricing shown per model.
- When you pick a model, the app **queries the API to discover that model's
  parameters** — resolutions, aspect ratios, quality levels, whatever that
  model supports — and builds the settings panel for you. Enum parameters
  become dropdowns, numeric ranges become validated text boxes. No guessing
  what a model accepts.
- The model you pick in Preferences becomes the default for new windows, but
  **every window can override the model and its parameters individually** via
  the ⋯ button — great for trying a different model on one idea without
  changing your setup.

### 🎲 Random prompt generator
A fun one: a dialog with themed dropdowns — humour, style, topic, colour, time
of day, mood. Hit **Randomize** to roll the dice, then **Build Prompt** to have
an LLM turn the combination into a rich, detailed image prompt. Any topic you
don't care about can be set to `<skip>` and it's left out entirely. It makes
generating randomized images a genuinely fun toy.

### 👁️ Image → prompt
Have an image you love? The app uses vision models to describe it as a fresh
generation prompt — so you can chase a similar look with any model you like.

### 💾 Images remember how they were made
When you save an image, the app writes a companion `.prompt` file alongside
the PNG containing:

- the **prompt** used,
- the **model** that generated it,
- the **parameters** it was generated with,
- and the **cost** of generating it.

Load the image back in later and you can see exactly how it was made — and the
loaded window picks up **that image's model and parameters** automatically, so
you can continue right where it left off, whatever model you're currently
using elsewhere.
Hover any thumbnail in the history panel to see when it was made, its size,
what it cost, and which model made it. Right-click a thumbnail for a context
menu: **Save** (the suggested filename is built from the image's *generation*
time, so old images keep their original timestamp), **Save All** (pick a
filename prefix and an output folder, and the whole history is written out),
**Remove** to discard it, **Copy Prompt**, and **Copy Image** to put the image
itself on the clipboard.

### 💰 Costs at a glanceThe status bar keeps track of your session: remaining **account balance** on
the left, **open windows** in the centre, and **total spent this session** on
the right (image generations, prompt building, and image→prompt analysis all
count). The session total resets each time the app loads, so you always know
what this sitting cost you.

You can also peek before you spend: hover the **Prompt->Image** or
**Image->Prompt** button and the tooltip shows an **estimate of what that
click will cost**, based on what that model and parameter combination has
*actually* cost you before. The first time a combination is used it says *cost
unknown*; after that, every real cost reported by the API folds into a running
average (the previous estimate and the latest cost weighted evenly), and the
averages are remembered between sessions in your local config.

### ✏️ Editing, kept in its place

Generation is the point; editing is deliberately modest. A compact toolbox
covers the touch-ups generated images usually need — annotation (paintbrush,
shapes, lines/arrows, text), cropping, an eraser, stamps, flood fill, and
quick effects (blur, sharpen, brightness/contrast, saturation, greyscale/sepia,
quantize, pixellate, edge detect). Draw an effect locally inside a size
circle, preview it on the whole image, then commit with **Apply to Image** —
everything goes through undo. The right-click canvas menu adds rotate, flip,
negative, and resize (×4 / ×2 / ÷2 / ÷4, clamped to 3000×2000). For anything
more, **Copy Image** hands the picture to a real editor.

## Getting started

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download).
2. Build and run:
   ```
   dotnet run --project "Image Generator"
   ```
3. Open **Edit → Preferences**, paste your
   [OpenRouter API key](https://openrouter.ai/keys), and pick your models
   (the Browse buttons show every model with its pricing).
4. Type a prompt, hit **Prompt->Image**, done.

Your API key is stored **encrypted** (keyed to your machine and user account) in
your OS user config folder (`~/.config/ImageGenerator/` on Linux,
`%APPDATA%\ImageGenerator\` on Windows) — never in the repo, and never sent
anywhere except OpenRouter.

## Built with

- [Avalonia 12](https://avaloniaui.net/) — cross-platform .NET UI
- [Dock.Avalonia](https://github.com/wieslawsoltes/Dock) — the MDI window
  system
- [OpenRouter](https://openrouter.ai/) — one API, dozens of image models
- [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) — MVVM
  plumbing
- [Noto Emoji](https://github.com/googlefonts/noto-emoji) — the sticker/stamp
  images bundled under `Image Generator/stamps/` are taken from or derived
  from Google's Noto Emoji artwork (Apache License 2.0; the font itself is
  SIL Open Font License 1.1). The licence texts ship alongside the stamps
  (`stamps/LICENSE-NotoEmoji-*.txt`).

## A note on scope

This app talks to OpenRouter only — that's the whole point. One account, one
key, every model. Local-model support and other providers were
deliberately left out to keep it simple. I might add that later, if I ever
get the money to buy a PC with a proper gfx card to run my own models.

Enjoy 🎨
