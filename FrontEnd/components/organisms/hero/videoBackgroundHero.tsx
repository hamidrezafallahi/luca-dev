import FullscreenHero from './fullscreenHero';
import type { HeroPresetProps } from './heroTypes';

export default function VideoBackgroundHero(props: HeroPresetProps) {
  return <FullscreenHero {...props} video />;
}
