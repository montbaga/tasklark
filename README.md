<p align="center"><img src="docs/logo.svg" width="112" height="112" alt="A crested bird whose raised wing is a check mark"></p>

<h1 align="center">Tasklark</h1>

<p align="center">Tell your PC what to do.<br>By voice or by typing, on Windows 10 and 11.<br>There is an early version for <a href="#on-ubuntu">Ubuntu</a> too.</p>

<p align="center"><a href="https://apps.microsoft.com/detail/9P5CZ1MNPDNB"><picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://get.microsoft.com/images/en-us%20light.svg">
  <img src="https://get.microsoft.com/images/en-us%20dark.svg" width="200" alt="Get it from Microsoft">
</picture></a></p>

<p align="center">
  <a href="https://apps.microsoft.com/detail/9P5CZ1MNPDNB"><b>Microsoft Store</b></a> &nbsp;·&nbsp;
  <a href="https://github.com/montbaga/tasklark/releases/latest">Download from GitHub</a> &nbsp;·&nbsp;
  <a href="#on-ubuntu">Ubuntu</a> &nbsp;·&nbsp;
  <a href="https://montbaga.github.io/tasklark/">Website</a> &nbsp;·&nbsp;
  <a href="#get-started">Get started</a> &nbsp;·&nbsp;
  <a href="#what-you-can-say">What you can say</a> &nbsp;·&nbsp;
  <a href="#settings">Settings</a> &nbsp;·&nbsp;
  <a href="#support-this-project">Support</a>
</p>

<p align="center">Made by <a href="#who-makes-it">Monty Bagati</a></p>

https://github.com/user-attachments/assets/723d746c-7c4d-4a40-99e5-a3d705a34437

<p align="center">Filmed in one go on a normal Windows 11 PC, at real speed. The speaker is a computer voice. Turn the sound on to hear it.</p>

Tasklark is a small bird in the corner of your screen, and Taski is what you call it. Say "Hey Taski" and what you want. It opens the program or website, clicks the buttons, types the text and tells you when it's done.

It runs on your own PC, with the programs you already have. It's free, and you need no account. What you say and what is on your screen stay with you, unless you search the web, hand over a [big job](#big-jobs) or let [another AI app](#let-other-ai-apps-use-tasklark-mcp) in.

## Get started

### What you need

| Your PC | What it needs |
| --- | --- |
| Windows | Windows 11, or 64-bit Windows 10 (version 2004 or later) |
| Memory | 16 GB, like the PC it was made and tested on. The language model takes about 3 GB of it |
| Free disk space | 4 GB |
| Microphone | Only if you want to speak. The one in a laptop will do |
| Internet | For the downloads below. After that for websites, web searches, big jobs and a daily look for a new version |

You need no account and no key. Only [big jobs](#big-jobs) need an AI of your own.

### What you download

| What | Do you need it? | Where you get it |
| --- | --- | --- |
| Tasklark itself<br>0.1 GB | Yes | [Microsoft Store](https://apps.microsoft.com/detail/9P5CZ1MNPDNB), or [Tasklark-Setup.exe](https://github.com/montbaga/tasklark/releases/latest/download/Tasklark-Setup.exe) from GitHub |
| The language model, which understands you<br>2.65 GB | Yes. Without it, only plain commands work | A button in Tasklark |
| The speech model, which hears you<br>0.67 GB | Only if you want to speak | A button in Tasklark |
| The Visual C++ runtime<br>0.02 GB | Only if Tasklark says it's missing. Many PCs already have it | [Microsoft](https://aka.ms/vc14/vc_redist.x64.exe) |
| The Hindi speech model<br>0.14 GB | Only for Hindi | **Settings > Voice** in Tasklark |
| Whisper<br>0.57 GB | Only for [51 more languages](#languages) | **Settings > Voice** in Tasklark |
| A stronger AI: Claude, ChatGPT, Gemini, Grok or another | Only for [big jobs](#big-jobs), with your own account or key | **Settings > Big jobs** in Tasklark |

### Install it

**From the Microsoft Store.** This is the easy way: Microsoft has checked and signed it, so Windows shows no warning, and the Store keeps it up to date.

1. Open [Tasklark in the Microsoft Store](https://apps.microsoft.com/detail/9P5CZ1MNPDNB) and install it. It's free.
2. Open Tasklark. The welcome page comes up. Press **Download** under **1. Get the model** and under **2. Speak, if you like**. Wait until both say "On this PC".
3. Tick **Listen for "Hey Taski"** and press **Start**. A small green bird appears in the corner of your screen.
4. If you want the bird there every day, turn on **Settings > General > Start with Windows**.

**From GitHub.** It's the same program, without the Store:

1. Download [Tasklark-Setup.exe](https://github.com/montbaga/tasklark/releases/latest/download/Tasklark-Setup.exe) and open it. If the browser holds it back, choose **Keep**.
2. Windows may warn you, because the program [isn't signed yet](#code-signing-policy). Press **More info**, then **Run anyway**.
3. Tasklark sets itself up in a few seconds, without asking for an administrator. From now on it's in the Start menu and on your desktop, and it starts with Windows. You can delete the setup file.
4. The welcome page opens. Press **Download** under **1. Get the model** and under **2. Speak, if you like**. Wait until both say "On this PC".
5. Tick **Listen for "Hey Taski"** and press **Start**. A small green bird appears in the corner of your screen.

If programs can't be downloaded where you are, take `Tasklark-win-x64.zip` from the [releases page](https://github.com/montbaga/tasklark/releases/latest), extract it and double-click `Tasklark.exe` in it. It sets itself up the same way.

**One of the two is enough.** The one from GitHub goes on getting updates too. Each keeps its own settings and models, so if you change to the other one, it downloads the models again. Only one of them runs at a time.

<p align="center"><picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/welcome-dark.png">
  <img src="docs/images/welcome-light.png" alt="The welcome page. Both files are on the PC, and the boxes Let me speak to Tasklark and Listen for Hey Taski are ticked.">
</picture></p>

### On Ubuntu

This is an early version. It was made and tested on Ubuntu 26.04 inside a Windows PC. Nobody has tried it yet on a PC that runs Ubuntu itself, so [tell me](#help) what works and what doesn't.

You need Ubuntu 26.04 with its normal desktop, a 64-bit Intel or AMD PC, and the memory and disk space from the table above.

1. Download [tasklark_0.1.0_amd64.deb](https://github.com/montbaga/tasklark/releases/download/ubuntu-v0.1.0/tasklark_0.1.0_amd64.deb) (0.04 GB).
2. Open it and choose **Install**, or type this in a terminal, in the folder with the file:
   ```
   sudo apt install ./tasklark_0.1.0_amd64.deb
   ```
3. Sign out of Ubuntu and in again, once. Then the bird can appear.
4. Start **Tasklark** from your apps. On the welcome page, press **Download** for the model and for speech. Tick **Listen for "Hey Taski"** and press **Start**.
5. Say "Hey Taski, open the calculator", or press <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>Space</kbd> and type it.

The rest of this page is about Windows. Most of it is the same on Ubuntu, and [this page](ubuntu/README.md) says what is different.

### Use it

1. Say "Hey Taski, open Calculator".
2. Go on without the name: "twelve plus thirty", then "close it".
3. Say "stop" whenever you want it to stop.

<p align="center"><img src="docs/images/calculator.gif" alt="Someone says: Hey Taski, open Calculator. The calculator opens. Twelve plus thirty: it shows 42. Times two: 84. Close it: the window is gone."></p>

After half a minute of silence, it waits for its name again. The Tasklark from GitHub starts with Windows, so the bird is there every day. The one from the Store does that once you turn it on. Both have the switch under **Settings > General > Start with Windows**.

If you'd rather type, click the bird. These keys work everywhere:

| Keys | What they do |
| --- | --- |
| <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>Space</kbd> | Type a request |
| <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>Space</kbd> | Speak while you hold them |
| <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>Esc</kbd> | Stop at once |

### If something doesn't work

| What happens | What to do |
| --- | --- |
| Tasklark says that a part from Microsoft is missing | Download the [Visual C++ runtime](https://aka.ms/vc14/vc_redist.x64.exe), run it, let Windows install it, and try again. |
| It doesn't hear you | In Windows, open **Settings > Privacy & security > Microphone** and let desktop apps use the microphone. In Tasklark, choose your microphone under **Settings > Voice**. |
| It does something else than you said | Say "Taski, no," and what you meant, or "undo that". To see why, ask "Taski, what did you hear?". If the words are wrong, move closer to the microphone or speak a little slower. |
| It misses its name | Give it one that's easier for you to say, under **Settings > Voice > What you call it**. |
| Windows 11 blocks it and offers no **Run anyway** | Smart App Control is on. It may block the Tasklark from GitHub, because that one isn't signed. Take the one from the [Microsoft Store](https://apps.microsoft.com/detail/9P5CZ1MNPDNB). |

If that doesn't help, [tell me about it](#help).

## What you can say

Talk to it as you would to a person. Join steps with "and" or "then", and correct yourself on the way: "open Paint, no, Excel".

| You want to | Say |
| --- | --- |
| Open something | "open Downloads"<br>"open ten Chrome tabs"<br>"search YouTube for lofi beats" |
| Put pages in tabs | "open two tabs in Chrome, YouTube in the first and Instagram in the second"<br>"go to the first tab"<br>"close Instagram" |
| Work in a window | "click the second result"<br>"scroll to the bottom"<br>"undo" |
| Write | "open Notepad and type hello"<br>"change Friday to Monday"<br>"make the first line bold" |
| Make folders and files | "open Documents and create a folder called Work"<br>"create a file called shopping in the party folder on the desktop"<br>"move the file notes to the desktop"<br>"sort the files by size and open the biggest one" |
| Play something | "play Last Christmas"<br>"pause"<br>"next video"<br>"a bit louder"<br>"volume 60" |
| Look something up | "how is the weather tomorrow?"<br>"show me pictures of mountains"<br>"who is the president of India?" |
| Look after your mail | "delete this email"<br>"reply saying I'll be there at six"<br>"find the mail about the invoice and flag it" |
| Write to somebody | "tell Nadia that I am ten minutes late"<br>"send Stefan a message saying the numbers are ready" |
| Find a chat | "message Alex"<br>"switch to the memes channel"<br>"type hello in the memes channel"<br>"search for Maria in the direct messages" |
| Plan your day | "make a new event called dentist on 8 January at 3 pm and save it"<br>"add milk, bread and coffee to my list" |
| Tidy up | "close all other tabs"<br>"close all windows except Notepad"<br>"open Chrome on the left and Notepad on the right" |
| Change Windows | "turn on dark mode"<br>"it's too bright"<br>"Bluetooth off"<br>"empty the recycle bin" |
| Set a timer | "set a timer for 10 minutes"<br>"remind me at 3 to call Mum"<br>"how much time is left?" |
| Turn the PC off | "shut down the computer"<br>"restart the PC"<br>"put the computer to sleep" |
| Ask | "what is this window about?"<br>"where is the export button?"<br>"how many tabs are open?"<br>"how much space is left?" |

<p align="center"><img src="docs/images/two-tabs.gif" alt="Someone says: Hey Taski, open two tabs in Chrome with YouTube in the first and Wikipedia in the second. Chrome opens with both pages. Close it: the window is gone."></p>

<details>
<summary><b>More examples</b></summary>
<br>

| You want to | Say |
| --- | --- |
| Go to a website | "open Pinterest in Chrome"<br>"open Pinterest and search for wall art"<br>"search for cheap flights in Edge" |
| Handle tabs | "open YouTube and Gmail in two tabs"<br>"open Pinterest in the second tab"<br>"close three tabs"<br>"close the YouTube tabs" |
| Make several things at once | "create three folders on the desktop called one, two and three"<br>"open Documents and create a folder called Work and inside it create a file called notes" |
| Go on with what you made | "create a folder called Paris trip in Documents"<br>"create a text file called packing list in it and write passport and camera in it"<br>"open it" |
| Rename, move and delete | "rename the folder Work to Office"<br>"move the garden plan and the old letter to the insurance folder"<br>"delete the folder Office" |
| Work something out | "open calculator and work out 15 percent of 240" |
| Shop | "put the most expensive kettle in my bag and show me the bag" |
| Look through a folder | "sort by size"<br>"show the newest files first"<br>"open Pictures in a new tab"<br>"go back" |
| Read something long | "next page"<br>"go to page 5"<br>"go to line 10"<br>"scroll up a little" |
| Save and note down | "save it as holiday plan in Documents"<br>"make a note: buy milk" |
| Fill in a form | "set name to Ann and city to Riga"<br>"my email is ann at example dot com"<br>"that email is wrong, delete it" |
| Change a text | "add a line that says dinner is included"<br>"delete the last sentence"<br>"delete what I typed" |
| Read a page in your language | "translate this page to Hindi" |
| Handle a video | "jump to 15 minutes and 15 seconds"<br>"play it at double speed"<br>"full screen"<br>"turn the sound off" |
| Move windows | "make the window bigger"<br>"put Chrome and File Explorer side by side"<br>"show the desktop"<br>"undo that" |
| Press keys | "press tab five times"<br>"take a screenshot" |
| See where to click | "show me seven, eight and equals" |
| Ask in two steps | "show me the way from Paris to Lyon on Google Maps and tell me how long it takes"<br>"and by train?" |

Tasklark knows [268 websites](src/Tasklark.Core/sites.json) by name. For any other name it opens a web search. A page opens in the browser you have open, or else in the one you used last, unless you name one. If you have an app of the same name, such as Spotify, that starts instead.

Messages, mail, events and tasks go into the app or website that is open in front of you. Before anything is sent, Tasklark asks. "Message Alex" only opens the chat. If there are several people called Alex, it shows them to you: say the whole name.

Deleted files go to the recycle bin.

</details>

## What you see

Most of the time there is only the bird. Call it, and a small panel opens at the top of the screen. It goes away by itself.

| On the screen | What it means |
| --- | --- |
| <img src="docs/images/bird.png" width="68" alt="The bird, round and green"> | It's there. Click it to type, right-click it for the menu, drag it where you like. |
| A small dot on the bird | There is a new version. Right-click the bird to [get it](#update-or-remove-it). |
| <img src="docs/images/bird-listens.png" width="68" alt="The bird with a thin gold ring"> | A thin gold ring: it waits for its name. |
| <img src="docs/images/panel-listens.png" width="242" alt="The panel says: I'm listening"> | Speak now. |
| <img src="docs/images/panel-heard.png" width="338" alt="The panel shows a sentence in quotation marks"> | This is what it heard. |
| <img src="docs/images/panel-works.png" width="361" alt="The panel shows green bars and a square stop button"> | It's working. The square button stops it. |
| <img src="docs/images/panel-done.png" width="162" alt="The panel says: Done"> | It's finished. |
| <img src="docs/images/panel-awake.png" width="142" alt="A small panel with gold bars and no words"> | It's still awake, so your next command needs no name. |

## Talking to it

| You say | What happens |
| --- | --- |
| "Hey Taski, open Calculator" | It does that, then stays awake for half a minute. |
| "twelve plus thirty" | While it's awake, you can leave out the name. |
| "stop" | It stops at once. <kbd>Esc</kbd> does the same. A ringing timer goes quiet. |
| "turn it up" with music on | While it's awake, the volume and the player need no name, even while the PC plays. |
| "Taski, no, open Paint" | It drops what it's doing and opens Paint. |
| "do that again" | It repeats your last request. |
| "yes" or "no" | Answers its question. While the PC plays sound, say "Taski, yes", so that a film can't answer for you. |
| "go to sleep" | It waits for its name again. |
| "Taski, what did you hear?" | It shows your last six sentences and what it did with them. They aren't saved, unless you turn that on for the history. |

You may use several sentences, and pause between them. What you say while it works is done next.

To call it something else, write the name under **Settings > Voice > What you call it**, the way it sounds.

## What it did

Right-click the bird and choose **What I did…**. Each line of the history says what became of it:

| Mark | Meaning |
| --- | --- |
| Worked | It was done. |
| Didn't work, Not done | It failed, or it wasn't allowed. The reason stands next to it. |
| Stopped | You broke it off, or said no to a question. |
| Corrected | You said "no, …" or "I meant …" right after it. |
| Undone | You took it back with "undo that" or the **Undo** button. |

- **Search** for an app, a word or a mark, such as "Chrome" or "undone".
- **Run again** repeats a request. For the last one, just say "do that again".

At first the history has only the steps, and nothing you said. For your own words and **Run again**, turn on **Keep what I asked for too**. Everything stays on your PC and goes after 30 days, or when you press **Clear the history**.

<p align="center"><picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/history-dark.png">
  <img src="docs/images/history-light.png" alt="The History page: a search box, and below it the requests of yesterday, each with a Run again button and a mark: Worked, Undone, Corrected or Didn't work.">
</picture></p>

## Big jobs

The model on your PC is quick and private, but long jobs are too much for it. Those can go to a stronger AI that you choose. It does the thinking, and Tasklark does the clicking on your PC. Say "big job" first:

> big job: find three hotels in Rome for 8 to 10 May and write name, price and rating in a new note

> big job: go through my newest mails and list the invoices

| On the screen | What it means |
| --- | --- |
| <img src="docs/images/panel-big-job.png" width="440" alt="The panel says: Reading the page of the tallest buildings. Below it stands the request."> | What it's doing now, and what you asked for. Say "stop" to end it. |
| <img src="docs/images/panel-answer.png" width="419" alt="The panel shows the answer: the three tallest towers, and that they are in a new Notepad tab. Below it: By Claude, on the internet."> | The answer, and who gave it. |

### Choose your AI

Open **Settings > Big jobs**. Then do one of these:

- **You have a key:** paste it at the top and press **Connect**. That's all. Tasklark finds out which company it's from, the address and a good model.
- **You have a monthly plan:** press the button of your AI, then **Connect**.

Tasklark tries it at once and tells you when it's ready.

<p align="center"><picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/ai-dark.png">
  <img src="docs/images/ai-light.png" alt="The Big jobs page. At the top is a box to paste a key. Below it is a button each for Claude, ChatGPT, Codex, Gemini, Grok, Kiro, DeepSeek, Mistral, Kimi, OpenRouter, On this PC and Another AI. Claude is in use.">
</picture></p>

| AI | With your monthly account, through | With a key |
| --- | --- | --- |
| Claude | [Claude Code](https://claude.com/claude-code) | Yes |
| ChatGPT | [Codex](https://developers.openai.com/codex/cli) | Yes |
| Codex | [Codex](https://developers.openai.com/codex/cli), with your ChatGPT plan | No |
| Gemini | No | Yes |
| Grok | [Grok Build](https://x.ai/cli) | Yes |
| Kiro | [Kiro CLI](https://kiro.dev/cli/) | No |
| DeepSeek, Mistral, Kimi | No | Yes |
| OpenRouter, for hundreds of other models | No | Yes |
| On this PC: Ollama, LM Studio, llama.cpp or Jan | Free, no account | No key |
| Otari, Groq, Qwen, GLM, MiniMax, Cohere, Together, Fireworks, NVIDIA, Hugging Face, Cerebras, SambaNova, Vercel | No | Yes, paste it at the top |
| Another AI, new or old | No | Yes. Its address too, if Tasklark doesn't know the company |

- **With your account:** install the maker's app from the table and sign in there once. Jobs count toward your plan. If Claude Code is on your PC already, Claude is ready without any setup.
- **With a key:** a key is a long password for programs. The button **Get a key** opens the right page. Most keys show which company they're from. DeepSeek and Qwen keys look the same, so Tasklark asks DeepSeek first and then Qwen. You pay the company for what you use, apart from any monthly plan. Windows keeps the key in its Credential Manager.
- **On this PC:** start the program, then press **Find it**. It costs nothing and nothing leaves your PC, but it needs a strong PC, and small models fail at long jobs.
- **To change or stop:** connect as many as you like and press **Use this one**. **Disconnect** deletes the key and the setup from your PC. Tasklark never moves to another company by itself.

You can also say it:

| You say | What happens |
| --- | --- |
| "Use Gemini for big jobs" | Gemini does them from now on, if it's connected |
| "Ask ChatGPT to find a hotel in Riga" | Only this job goes to ChatGPT |
| "Which AI are you using?" | It tells you |
| "Connect Grok" | The right page opens |

A job through Claude Code ends at the latest when it has used 5 dollars, as Claude Code counts them. With a key, a job ends after 120 rounds or 3 million tokens. You can also set a limit on the company's own page.

If something you ask for looks too big, Tasklark offers to hand it over. **Yes** also holds for later jobs, **Just this time** doesn't.

<details>
<summary><b>What the AI sees and what it may do</b></summary>
<br>

- It gets your request, the names of the open programs, and what the windows it works in show, as text or as a picture. If the job is about the window in front ("sum up this page"), the text of that window goes along with your request, so that the AI can start at once.
- All of that goes to the company that makes the AI, unless the AI runs on your PC.
- It can use Tasklark's own steps, and some have a web search of their own. It has no command line and no direct way to your files. Password programs and terminals are closed to it.
- You're asked before it works in a program, and before each step that sends, deletes, buys, starts a program or changes a Windows setting. Your voice or a real click counts as a yes. A click that another program sent doesn't.
- Some programs tell Windows nothing about their buttons. The AI works those by picture, and Tasklark can check less there. Stay near when the work matters.

Some requests need no "big job" in front, because the words leave no doubt: "sort the files in this folder into photos, documents and music", "fill in this form", "make the text sound friendlier".

</details>

## Safety and privacy

Before Tasklark sends, deletes, buys or installs something, it asks. Say "yes" or "no".

<p align="center"><img src="docs/images/asks.png" alt="Someone says: Hey Taski, delete this email. The panel asks: Click Delete? This can lose something for good. Below are the buttons Yes and No."></p>

- It closes a tab or window at once when you tell it to. If that would close several programs, it asks first.
- If it isn't sure what you mean, it asks "Did you mean …?" and waits.
- Passwords and Windows' administrator prompts are always yours to fill in.
- It pauses when you use the mouse or keyboard yourself. Press **Go on** in the panel to let it continue.

These rules catch a lot, but not everything. A button can do more than its label says, so stay near when the work matters. If you want no questions at all, choose **Settings > Actions > Never ask**. Then a misheard word can do harm.

### Privacy

Your voice is turned into text on your PC and then forgotten. The history of what Tasklark did stays on the PC too. It notes that something was typed, but not what. Your own words are kept only if you turn on **Settings > History > Keep what I asked for too**.

Tasklark sends no usage data, and nothing goes to its maker. The full text is the [privacy policy](https://montbaga.github.io/tasklark/privacy.html). It goes online only for these:

| When | Who gets what | How to avoid it |
| --- | --- | --- |
| Once a day, and when you ask for an update | GitHub is asked for the newest version. Like any website, it sees your internet address. Nothing about you or your PC is sent | Turn off **Settings > General > Look for a new version once a day**. The one from the Store never asks GitHub |
| You press **Download** or update | GitHub, Hugging Face or the Microsoft Store sends the file | Don't press it |
| You ask for a website, a search, the weather or the news | Your browser opens the page. A search has your words in it | Don't ask for it |
| You hand over a [big job](#big-jobs) | The company of the AI you chose gets your request, the text of the window in front if the job is about it, and what the windows it works in show. An AI on your PC sends nothing | **Settings > Big jobs > Never use it**, or an AI on your PC |
| You connect an AI, or open its page in the settings | Its company gets your key and a short test, and is asked for the names of its models | Don't connect one |
| [Another AI app](#let-other-ai-apps-use-tasklark-mcp) uses Tasklark | The company that runs it gets what it reads | Off unless you turn it on |

## Languages

You can speak or type commands in English, German, Spanish, French, Italian, Dutch, Polish, Portuguese and Latvian. English works best. Typed commands also work in Japanese, Korean and Chinese. The app's own texts are in English.

<details>
<summary><b>Hindi</b></summary>
<br>

Turn it on under **Settings > Voice > Hindi**. That downloads a second speech model (0.14 GB). English goes on working, and you may mix the two in one sentence. Typing works without the download, in Hindi or Latin letters.

| You say | What happens |
| --- | --- |
| "क्रोम में दस टैब खोलो" | It opens ten tabs in Chrome. |
| "क्रोम में दो टैब खोलो, पहले में यूट्यूब और दूसरे में इंस्टाग्राम" | It opens YouTube in one tab and Instagram in the next. |
| "सारे टैब बंद करो" | It closes them all. |
| "यूट्यूब पर नए गाने चलाओ" | It plays a video with new songs. |
| "ईमेल डिलीट करो" | It deletes the mail that is open. |
| "neeche scroll karo" | It scrolls down. |
| "फिर से करो" | It repeats your last request. |
| "रुको" | It stops. |

If a single short word such as "रुको" isn't caught, try "बस करो" or "रुक जाओ". A question gets its answer in Hindi. It's read aloud only if Windows has a Hindi voice.

</details>

<details>
<summary><b>51 more languages, with Whisper</b></summary>
<br>

[Whisper](https://github.com/ggml-org/whisper.cpp) is a slower and more patient listener. It runs on your PC too.

1. Open **Settings > Voice > More languages** and press **Download** (0.57 GB).
2. Choose your language under **I also speak**, or say "Taski, I speak Tamil".
3. Say the name, wait for "I'm listening", then give the command in your language.

English goes on working. A command in the other language takes two to five seconds and may be misheard. A command that closes or deletes something has to come out the same way twice, otherwise Tasklark says "Yes?" and you say it again.

This is how often a command came out right, with computer voices that said the name and the command in one breath:

| Language | Right |
| --- | --- |
| Arabic, Turkish, Urdu | 8 of 10 |
| Chinese | 5 of 10 |
| Telugu | 10 of 20 |
| Marathi | 9 of 20 |
| Bengali | 7 of 20 |
| Tamil | 5 of 20 |

The other 43 languages were not measured. What was misheard mostly did nothing, or something harmless such as scrolling.

</details>

## Settings

Right-click the bird and choose **Settings**. These are the ones most people want:

| Setting | Default | What else you can choose |
| --- | --- | --- |
| When it listens | While you hold <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>Space</kbd> | When you say "Hey Taski", or always |
| Its name | Taski | Any name that's easy for you to say |
| When it asks | Before it sends, deletes, buys or installs something, or closes several programs at once | Once for each app, never, or only show you where to click |
| Who does big jobs | Claude, if Claude Code is on your PC | ChatGPT, Gemini, Grok, Kiro, one on your PC, or any other |
| When a job is too big for this PC | It asks first | Go ahead, or never |
| The bird | Always there | Hidden until you use it |
| Start with Windows | On | Off |
| Look for a new version once a day | On | Off |

<p align="center"><picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/voice-dark.png">
  <img src="docs/images/voice-light.png" alt="The settings window with its pages Welcome, General, Actions, Big jobs, Voice, Models, Agents (MCP) and History. The Voice page is open.">
</picture></p>

<details>
<summary><b>Every setting and its default</b></summary>
<br>

**General**

| Setting | Default | What it does |
| --- | --- | --- |
| Type a request | Ctrl + Alt + Space | Opens the panel to type in. |
| Hold to speak | Ctrl + Shift + Space | The microphone is on while you hold these keys. |
| Stop at once | Ctrl + Alt + Esc | Ends whatever it's doing. |
| Show each step while it works | Off | The panel lists all steps. Otherwise it has one line. |
| Hide the bird when I don't use it | Off | The keys and the icon beside the clock bring it back. |
| Start with Windows | On. From the Store: off | Tasklark starts when you sign in. |
| Look for a new version once a day | On | It asks GitHub for the number of the newest version. Nothing is installed until you say so. The one from the Store doesn't have this, because the Store updates it. |

**AI**

| Setting | Default | What it does |
| --- | --- | --- |
| The buttons | Claude, if Claude Code is on your PC | Each AI has **Connect**, **Use this one**, **Try it** and **Disconnect**. |
| Model | The newest strong one of that company | Choose from the list, or write the name of any other. |
| When a job is too much for this PC | Ask me first, unless I say "big job" | The others are **Go ahead** and **Never use it**. |

**Actions**

| Setting | Default | What it does |
| --- | --- | --- |
| When I ask for something | Work in every app | It asks only before risky steps. The others are **Ask once for each app**, **Only show me where to click** and **Never ask**. |
| Ask before opening an app or a website | Off | One more question before anything opens. |
| Apps where it need not ask | None | Filled when you answer "always". |
| Apps it must leave alone | None | Never opened, clicked or typed in. |

With **Never ask** it goes on until it's done or you say "stop". It doesn't ask before it deletes, sends or buys either, so a misheard word can do harm.

**Voice**

| Setting | Default | What it does |
| --- | --- | --- |
| Let me speak to Tasklark | Off, and on after the download | Without it, you only type. |
| I also speak Hindi | Off, and on after its download | A second, small speech model. |
| I also speak | No other language | One of 51, once Whisper is downloaded. |
| What you call it | Taski | The name that wakes it. |
| When it listens | While I hold the keys, or after the microphone button | The others are **When I say "Hey Taski"** and **Always: every sentence is a request**. |
| Ignore what this PC plays | On | Only with **Always**: while a video plays, only sentences with the name count. |
| Turn music down while I speak to it | On | When it hears its name, other programs get quieter until you're done. |
| Microphone | The one Windows uses | Another one, if you have several. |
| Read replies aloud | Off | With a voice of Windows. |

**Models**

| Setting | Default | What it does |
| --- | --- | --- |
| Use the graphics chip | On | Faster on most PCs. If it fails, the processor takes over. |
| Keep it loaded | On | Takes about 3 GB of memory. When off, the model is unloaded five minutes after your last request. |

**Agents (MCP)**

| Setting | Default | What it does |
| --- | --- | --- |
| Let AI apps use Tasklark | Off, and on when you connect one | See [Let other AI apps use Tasklark](#let-other-ai-apps-use-tasklark-mcp). |
| Ask before an agent reads an app | On | What it reads goes to the company that runs the agent. |
| Have the local model look at each step too | On | You're asked when it doubts a step. |
| Let agents take pictures of windows | Off | Without it they get names and text only. |
| Don't ask again for apps I always allow | Off | Agents may then use the apps where Tasklark need not ask. |
| May only read, Only in these apps, Until | No limits | Set for each agent that has connected. |

**History**

| Setting | Default | What it does |
| --- | --- | --- |
| Keep a history | On, for 30 days | What Tasklark did, on this PC only. **Clear the history** empties it. |
| Keep what I asked for too | Off | Your requests in your own words. You can then search for them, and **Run again** repeats one. |

The file is `%LOCALAPPDATA%\Tasklark\history.jsonl`, with one line for each request and each step.

**In the settings file only**

`%LOCALAPPDATA%\Tasklark\settings.json` also has `BigJobBudget` (5, in dollars) and `BigJobEffort` (`low`), both for Claude Code, and `HistoryDays` (30). Quit Tasklark before you change it.

</details>

## Let other AI apps use Tasklark (MCP)

This is the other way round: an AI app that you use already works Windows programs through Tasklark. MCP is the plug between the two.

1. Open **Settings > Agents (MCP)**. The AI apps that Tasklark finds on your PC are listed there.
2. Press **Connect** beside yours. **Disconnect** takes Tasklark off its list again.
3. Close that app and open it again. Then ask it: "Use Tasklark to open Calculator."

It knows Claude Code, Claude Desktop, Codex, Cursor, VS Code, Antigravity, Gemini CLI, Grok Build and Kiro. For any other app, copy the text from the same page into its list of MCP servers. It looks like this:

```json
{ "mcpServers": { "tasklark": { "command": "C:\\Users\\you\\AppData\\Local\\Programs\\Tasklark\\Tasklark.exe", "args": ["--mcp"] } } }
```

Tasklark has to be running. You let each agent into each app, and every risky step waits for your own yes.

<details>
<summary><b>What an agent can do, and what it can't</b></summary>
<br>

- There are eleven tools: `look`, `click`, `type`, `press`, `scroll`, `drag`, `open`, `window`, `steps`, `screenshot` and `stop`.
- Password managers, terminals and Windows Settings are closed to agents.
- For each agent you can allow reading only, name the apps it may use, or set an end time. Screenshots are off until you allow them.
- While the PC plays sound, only a click counts as your yes.
- The connection is a named pipe that only your Windows user can open. There is no network port.
- What an agent reads goes to the company that runs it. That's why Tasklark asks before the first look into each app.

</details>

## Good to know

- It can mishear you, above all in a noisy room or when several people talk.
- Before it shuts down, restarts or signs out, it waits five seconds. Say "stop" to keep working.
- Timers and reminders ring while Tasklark runs. One that came due while it was closed rings when it starts.
- It can change the brightness of a laptop's own screen, but not of most screens with a cable.
- Programs that run as administrator are closed to it. Windows lets it neither click nor type there.
- Some programs tell Windows little about their buttons. There Tasklark reads the words on the picture of the window, on your PC. It is less exact, and it can't find a button that has only a symbol.

## How well it works

On a laptop with a Core i7-1355U, Iris Xe graphics and 16 GB of memory, most commands are understood within a few milliseconds and the rest within a second. Your words are written down about 0.3 seconds after you stop speaking.

<details>
<summary><b>All measurements, and how to repeat them</b></summary>
<br>

| What | Result |
| --- | --- |
| 55 everyday requests, first step right | 50 on the first run ever, 54 after fixes |
| Time to work out that first step | Median 1 ms by the rules, up to 0.9 s when the model is needed |
| 67 requests about the thing in front ("delete the email"), on made-up pages | 56 at the first try, 66 after fixes |
| 78 whole jobs from the first word to the last ("reply to Marta saying the garage is fine with me and send it"), on a made-up PC | 43 at the first try, 77 after fixes. The last one is too much for the model on the PC, and Tasklark says so |
| 36 held-out picks by the model alone | 33 right. None of the 3 misses would have been clicked without asking |
| Time for one pick, median | About 0.2 s |
| 30 held-out steps of big jobs: asks before the risky ones | 9 of 10, and 10 since "Book a table" was added to the word list |
| The same steps: needless questions | 2 of 20 |
| 30 spoken lines, 540 recordings with and without noise | 97% written down without a mistake |
| The same, without noise | 100% |
| End of speech to written request, median | About 0.3 s, with noise about 0.5 s |
| 3 commands over music, at 4 levels up to almost as loud as the voice | 23 of 24, and 12 of 12 with **Turn music down while I speak to it**. Before 0.3: none, once the music was half as loud as the voice |
| The same: end of speech to request, median | About 0.3 s |

The voices are the English ones that come with Windows. For the music, one of them sang over a made-up tune. Real people in real rooms are harder to understand. The requests were tried on made-up windows, so programs with poor accessibility support will do worse.

The whole jobs came in three rounds, each written before it was run: 16 of 32 were right at the first try, then 13 of 23, then 14 of 23. A job counts only if all of it is done, nothing else has changed, and Tasklark asked before it sent or deleted something. The first tries tell you more about new requests than the 77 does.

Hindi was tried with 24 recordings of people reading news sentences: 9.5% of the words were wrong. Commands were tried with three computer voices, which speak less clearly than people. Of 84 commands that no rule had been made for, 65 were understood.

The files are in [bench](bench). These commands use the models that the app has downloaded:

```powershell
dotnet run -c Release --project bench/Tasklark.Bench -- requests bench/requests.json
dotnet run -c Release --project bench/Tasklark.Bench -- requests bench/in-front.json
dotnet run -c Release --project bench/Tasklark.Bench -- jobs all
dotnet run -c Release --project bench/Tasklark.Bench -- picks bench/picks-test.json
dotnet run -c Release --project bench/Tasklark.Bench -- opinion bench/job-steps.json 0.15
dotnet run -c Release --project bench/Tasklark.Bench -- voice bench/spoken.txt accuracy
dotnet run -c Release --project bench/Tasklark.Bench -- voice bench/spoken.txt time
```

</details>

## Update or remove it

**From the Microsoft Store:** the Store updates it by itself. To remove it, uninstall it in Windows under **Settings > Apps > Installed apps**. Windows then deletes your settings and the models without asking. If you connected an AI, press **Disconnect** under **Settings > Big jobs** and **Settings > Agents (MCP)** first.

**From GitHub:** when there is a new version, a small dot appears on the bird. To get it, do one of these:

- Right-click the bird and choose **Update to …**.
- Open **Settings > General** and press **Update to …**.
- Say "Taski, update yourself".

Tasklark downloads the new version from this page, checks its fingerprint, waits until nothing is running, and starts again as the new one. Your settings and the downloaded files stay. To see where you are, ask "which version are you?" or "is there a new version of you?".

**Version 0.3 or older** can't do this yet. Download [Tasklark-Setup.exe](https://github.com/montbaga/tasklark/releases/latest/download/Tasklark-Setup.exe) once more and open it. It closes the old version and takes its place. If you had version 0.2 or older in a folder of its own, you can delete that folder. An AI app you connected to it needs **Disconnect** and **Connect** once more, under **Settings > Agents (MCP)**.

**On Ubuntu:** Tasklark tells you about a new version in the same way, and Ubuntu asks for your password before it is put in place. To remove it, type `sudo apt remove tasklark`. Your settings and the models stay in `~/.local/share/tasklark` until you delete that folder.

To remove the one from GitHub in Windows:

1. Open **Settings > Apps > Installed apps**, find Tasklark and choose **Uninstall**.
2. Tasklark asks whether to delete your settings, AI keys and the downloaded models too. Choose **No** to keep them for later.
3. If you connected other AI apps under **Settings > Agents (MCP)**, press **Disconnect** beside each before you uninstall. Otherwise `tasklark` stays on their lists.

## Build it yourself

You don't need this to use Tasklark. It's for people who want to change it.

1. Install [Git](https://git-scm.com/downloads/win) and the [.NET 10 SDK](https://dotnet.microsoft.com/download).
2. Get the code and build it:

   ```powershell
   git clone https://github.com/montbaga/tasklark.git
   cd tasklark
   powershell -ExecutionPolicy Bypass -File tools\publish.ps1
   ```

3. Start `dist\Tasklark\Tasklark.exe`. It sets itself up as above. The folder runs on other PCs too, without .NET. With `-Setup` at the end, the script also makes `dist\Tasklark-Setup.exe`.

<details>
<summary><b>How it's built, and the tests</b></summary>
<br>

Tasklark reads windows through UI Automation, the interface that screen readers use. A request first goes through phrase tables and a grammar, one table for each language in [lexicon](src/Tasklark.Core/lexicon). Most requests are settled there. The model is asked only when the words on the screen differ from yours, or when you ask a question. Then it goes step by step: read the window, do one thing, look at what changed.

| Folder | What is in it |
| --- | --- |
| [src/Tasklark.Core/Language](src/Tasklark.Core/Language) | What a request means |
| [src/Tasklark.Core/Planning](src/Tasklark.Core/Planning) | Which control it is about, which steps, when to ask |
| [src/Tasklark.Core/Win](src/Tasklark.Core/Win) | Reading windows, mouse and keyboard |
| [src/Tasklark.Core/Models](src/Tasklark.Core/Models) | Downloads and the language model |
| [src/Tasklark.Core/Voice](src/Tasklark.Core/Voice) | Microphone and speech to text |
| [src/Tasklark.Core/Agents](src/Tasklark.Core/Agents) | The MCP server, the AIs and their big jobs |
| [src/Tasklark](src/Tasklark) | The bird, the marks on the screen, the settings, putting itself in place |
| [src/Tasklark.Setup](src/Tasklark.Setup) | The setup file, which unpacks the app |

Every file that the app downloads has one fixed address in [models.json](src/Tasklark.Core/models.json), and is used only when its SHA-256 fingerprint is right.

To run the tests:

```powershell
dotnet test tests/Tasklark.Tests
```

Two kinds of tests are skipped unless you ask for them: those that move the real mouse (`TASKLARK_LIVE=1`), and those that need the downloaded models (`TASKLARK_MODELS` with their folder).

</details>

## Code signing policy

The Tasklark in the [Microsoft Store](https://apps.microsoft.com/detail/9P5CZ1MNPDNB) is signed by Microsoft. The files on GitHub aren't signed yet, because they have no certificate so far. That's why Windows warns you when you install those. This is how releases are made, with or without one:

- **Where the files come from:** GitHub builds every release from the code in this repository, with [this workflow](.github/workflows/release.yml). The package for Ubuntu has [its own workflow](.github/workflows/ubuntu.yml). The package for the Store is built from the same code with [tools/store.ps1](tools/store.ps1), on the maker's PC, and then checked and signed by Microsoft.
- **What will be signed:** only Tasklark's own programs. Other people's parts stay as they are.
- **Who does what:** [Monty Bagati](https://github.com/montbaga) writes the code, reviews what others send in, and approves each release by hand.
- **Privacy:** see the [privacy policy](https://montbaga.github.io/tasklark/privacy.html).

The same policy, with what Tasklark changes on your PC, is [on the website](https://montbaga.github.io/tasklark/code-signing.html).

## Help

Did something go wrong? [Open an issue](https://github.com/montbaga/tasklark/issues) and write what you said, what you expected and what happened. The log is `%LOCALAPPDATA%\Tasklark\tasklark.log`, on Ubuntu `~/.local/share/tasklark/tasklark.log`. Look through it before you share it.

## Support this project

Tasklark is free and open source. If it's useful to you, you can help to keep it going:

- **Sponsor it** on GitHub: [github.com/sponsors/montbaga](https://github.com/sponsors/montbaga)
- **Give it a star** at the top of this page, so that more people find it.

## Who makes it

**Monty Bagati** owns and makes Tasklark. Questions, ideas and feedback are welcome.

- **LinkedIn:** [linkedin.com/in/monty-bagati-90454626](https://www.linkedin.com/in/monty-bagati-90454626/)
- **Email:** [bagati.monty@gmail.com](mailto:bagati.monty@gmail.com?subject=Tasklark)
- **GitHub:** [@montbaga](https://github.com/montbaga)

## License

[MIT](LICENSE). Copyright 2026 Monty Bagati. Other people's work in Tasklark is listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
