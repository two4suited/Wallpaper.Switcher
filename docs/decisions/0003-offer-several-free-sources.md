---
status: "accepted"
date: 2026-12-26
decision-makers: Brian Sheridan
---

# Offer several free photo sources and let the user choose

## Context and Problem Statement

The wallpaper should change daily, and one source offers limited variety. Where should photos come from?

## Considered Options

* Bing only
* Several free sources the user picks from
* A stock photo API (Unsplash, Pexels, Pixabay)

## Decision Outcome

Chosen option: "Several free sources the user picks from": Bing, Wikimedia Commons, National Park Service, NASA picture of the day and a local folder.

### Consequences

* Good, because the user chooses the kind of picture.
* Bad, because each source is an integration that can break.
* Bad, because the National Park Service needs a key.

## More Information

NASA is read from the Astronomy Picture of the Day feed at science.nasa.gov, because the api.nasa.gov service stopped answering. Many of its pictures belong to people outside NASA; the app shows the credit the feed gives.

Later additions: Wikimedia Commons picture of the day, Earth photos from the space station in NASA's image library, and ESO's picture of the week.

Unsplash and Pexels do not allow wallpaper apps, and Pixabay restricts using its images on their own. New Flickr keys need a paid account.

Several sources can be chosen at once. They take turns, one picture each time the wallpaper changes, and one that fails is passed over. When it changes more often than daily, a daily source gets at most one turn a day.
