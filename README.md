![Elympics](Documentation~/images/logo-light.png#gh-dark-mode-only)
![Elympics](Documentation~/images/logo-dark.png#gh-light-mode-only)

![Platforms](https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2FElympics%2FUnity-SDK%2Fmain%2Fpackage.json&query=%24.unity&label=Platform&logo=unity&prefix=Unity%20&suffix=%2B&color=black)
![License: Commercial](https://img.shields.io/badge/License-Commercial-white.svg?style=flat)
![Language](https://img.shields.io/badge/Language-CSharp-239120.svg?logo=csharp&style=flat)
[![Discord](https://img.shields.io/badge/Discord-Elympics-white?logo=Discord&style=flat)](https://discord.gg/Xh6AR2mceg)

# Elympics

> Remember to ask all questions on our [Discord server](https://discord.gg/Xh6AR2mceg)!

## What is Elympics?

Elympics is a complete package for multiplayer games. With this SDK you will be able to create a server authoritative, esports grade multiplayer game experience in Unity, just as you would work on a single player.

> Find out more [here](https://elympics.cc/)

---

## How to install Elympics?

Simply add this package in Unity (using Unity Package Manager and git) with `https://github.com/Elympics/Unity-SDK.git`

## Basic assumptions of Elympics

The idea behind parallel simulation execution is available [here](https://elympics.medium.com/elympics-multiplayer-services-how-it-works-3205bff2b2ff)

Find out more in our official documentation: https://docs.elympics.ai/.

## Keeping server code out of client builds

`[ElympicsServerBuildOnly]` and `[ElympicsClientBuildOnly]` strip the code of marked methods and types from the other
side's player builds. **Stripped methods still exist and return `default`, the attributes are not a role check (keep
your `Elympics.IsServer` guards), and fields and serialized data are not stripped.** Read
[Build-only code stripping](Documentation~/BuildOnlyStripping.md) before you use them.
