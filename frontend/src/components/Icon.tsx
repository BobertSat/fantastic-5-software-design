// Small line icons (menu groups, the phone menu button), drawn in the text colour (24 x 24, 1.8 px stroke).
const paths = {
  bank: 'M3 9 12 4l9 5M4.5 9.5h15M6 10v7.5M10 10v7.5M14 10v7.5M18 10v7.5M4 18h16M3 20.5h18',
  wealth: 'M4 7.5c0-1.4 3.6-2.5 8-2.5s8 1.1 8 2.5-3.6 2.5-8 2.5-8-1.1-8-2.5zM4 7.5v4.5c0 1.4 3.6 2.5 8 2.5s8-1.1 8-2.5V7.5M4 12v4.5c0 1.4 3.6 2.5 8 2.5s8-1.1 8-2.5V12',
  borrowing:
    'M2 11.5 5.5 8l3.5 1.5L12 8l3 .5 3.5 3.5M22 11.5 18.5 15M2 11.5l4.5 4.5M12 8 8.5 11.5a1.4 1.4 0 0 0 2 2L13 11l4.5 4M15.5 17l-2-2M13 18.5l-2-2M10.5 19l-1.5-1.5M6.5 16l2.5 2.5a1.4 1.4 0 0 0 2-2',
  home: 'M4 11 12 4l8 7M6 9.5V20h12V9.5M10 20v-5h4v5',
  car: 'M5.6 16H3v-3l2.6-1L8 8.5h7.5L19 12l2 .5V16h-2.6M9.4 16h5.2M7.5 14.3a2 2 0 1 1 0 4 2 2 0 0 1 0-4zM16.5 14.3a2 2 0 1 1 0 4 2 2 0 0 1 0-4zM5.6 12H19M11.8 8.5V12',
  snowflake:
    'M12 3L12 21M9.6 5L12 7.2L14.4 5M9.6 19L12 16.8L14.4 19M19.79 7.5L4.21 16.5M16.86 6.42L16.16 9.6L19.26 10.58M4.74 13.42L7.84 14.4L7.14 17.58M19.79 16.5L4.21 7.5M19.26 13.42L16.16 14.4L16.86 17.58M7.14 6.42L7.84 9.6L4.74 10.58',
  unlock: 'M7.5 11V8a4.5 4.5 0 0 1 8.7-1.6M5 11h14v10H5zM12 15v2.5',
  key: 'M15 4.5a4.5 4.5 0 1 1 0 9 4.5 4.5 0 0 1 0-9zM11.8 12.2 4 20M6.5 17.5l2.5 2.5M9 15l2.5 2.5',
  gauge: 'M4.5 17.5a8 8 0 1 1 15 0M12 13.5l3.5-4.5M12 13.5h.01',
  ban: 'M12 3a9 9 0 1 1 0 18 9 9 0 0 1 0-18zM5.7 5.7l12.6 12.6',
  left: 'M14.5 6 8.5 12l6 6',
  right: 'M9.5 6l6 6-6 6',
  menu: 'M4 7h16M4 12h16M4 17h16',
  close: 'M6 6l12 12M18 6 6 18',
} as const;

export type IconName = keyof typeof paths;

export function Icon({ name, size = 20 }: { name: IconName; size?: number }) {
  return (
    <svg className="icon" viewBox="0 0 24 24" width={size} height={size} aria-hidden="true" focusable="false">
      <path d={paths[name]} fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" />
    </svg>
  );
}
