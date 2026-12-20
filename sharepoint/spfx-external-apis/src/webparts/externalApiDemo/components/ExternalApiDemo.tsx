import * as React from 'react';
import {
  DefaultButton,
  MessageBar,
  MessageBarButton,
  MessageBarType,
  PrimaryButton,
  Spinner,
  SpinnerSize
} from '@fluentui/react';
import styles from './ExternalApiDemo.module.scss';
import { describeError } from '../../../services/describeError';
import { ApiError } from '../../../services/errors';
import { DisplayItem, ItemsReader } from '../../../services/items';

export interface IExternalApiDemoProps {
  heading: string;
  sourceLabel: string;
  /** Settings problems found before any request is sent; the web part does not call the API while there are any. */
  problems: string[];
  createReader: () => Promise<ItemsReader>;
}

interface ViewState {
  items: DisplayItem[];
  nextLink?: string;
  loading: boolean;
  error?: ApiError;
}

const EMPTY: ViewState = { items: [], loading: false };

// #region component-load-cancel
export default function ExternalApiDemo(props: IExternalApiDemoProps): React.ReactElement {
  const [state, setState] = React.useState<ViewState>(EMPTY);
  const current = React.useRef<AbortController | undefined>(undefined);

  // Leaving the page, or the web part being removed, cancels whatever is in flight.
  React.useEffect(() => {
    const inFlight = current;
    return () => inFlight.current?.abort();
  }, []);

  const load = async (more: boolean): Promise<void> => {
    current.current?.abort();
    const controller = new AbortController();
    current.current = controller;
    setState((s) => ({ ...s, loading: true, error: undefined, items: more ? s.items : [] }));
    let reader: ItemsReader;
    try {
      reader = await props.createReader();
    } catch (e) {
      const message = e instanceof Error ? e.message : String(e);
      setState((s) => ({ ...s, loading: false, error: { kind: 'network', message } }));
      return;
    }
    const result = more && state.nextLink
      ? await reader.nextPage(state.nextLink, controller.signal)
      : await reader.firstPage(controller.signal);
    if (current.current !== controller) {
      return; // a newer request replaced this one
    }
    setState((s) => result.ok
      ? { items: more ? s.items.concat(result.value.items) : result.value.items, nextLink: result.value.nextLink,
          loading: false }
      : { ...s, loading: false, error: result.error });
  };
  // #endregion

  const blocked = props.problems.length > 0;
  const described = state.error ? describeError(state.error) : undefined;
  const status = state.loading ? 'Loading items.'
    : state.error ? described!.title
    : state.items.length ? `${state.items.length} items shown${state.nextLink ? ', more available' : ''}.`
    : 'No items loaded yet.';

  return (
    <section className={styles.externalApiDemo} aria-labelledby="external-api-demo-heading">
      <h2 id="external-api-demo-heading" className={styles.heading}>{props.heading}</h2>
      <p className={styles.source}>{props.sourceLabel}</p>

      {blocked && (
        <MessageBar messageBarType={MessageBarType.warning} isMultiline>
          The web part will not call the API until these settings are corrected:
          <ul>{props.problems.map((p) => <li key={p}>{p}</li>)}</ul>
        </MessageBar>
      )}

      <div className={styles.actions}>
        <PrimaryButton text="Load items" onClick={() => { load(false).catch(() => undefined); }}
          disabled={blocked || state.loading} />
        <DefaultButton text="Cancel" onClick={() => current.current?.abort()} disabled={!state.loading} />
        {state.loading && <Spinner size={SpinnerSize.small} ariaLive="off" />}
      </div>

      <p role="status" className={styles.status}>{status}</p>

      {described && (
        <MessageBar
          messageBarType={state.error!.kind === 'cancelled' ? MessageBarType.info : MessageBarType.error}
          isMultiline
          actions={described.canRetry
            ? <MessageBarButton onClick={() => { load(false).catch(() => undefined); }}>Try again</MessageBarButton>
            : undefined}
        >
          <strong>{described.title}</strong>
          {described.detail && <span> {described.detail}</span>}
        </MessageBar>
      )}

      {state.items.length > 0 && (
        <ul className={styles.items} aria-label="Items" aria-busy={state.loading}>
          {state.items.map((item) => (
            <li key={item.id} className={styles.item}>
              <span className={styles.title}>{item.title || '(untitled)'}</span>
              {item.updated && <time className={styles.updated} dateTime={item.updated}>
                {new Date(item.updated).toLocaleString()}</time>}
            </li>
          ))}
        </ul>
      )}

      {state.nextLink && !state.loading && (
        <DefaultButton text="Load more" onClick={() => { load(true).catch(() => undefined); }} />
      )}
    </section>
  );
}
