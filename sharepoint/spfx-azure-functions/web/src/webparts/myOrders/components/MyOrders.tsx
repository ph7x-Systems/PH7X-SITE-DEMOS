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
import styles from './MyOrders.module.scss';
import { describeOutcome } from '../../../services/describeOutcome';
import { Order, OrdersClient, OrdersOutcome } from '../../../services/orders';

export interface IMyOrdersProps {
  heading: string;
  /** Settings problems found before any request is sent; the web part does not call the API while there are any. */
  problems: string[];
  createClient: () => Promise<OrdersClient>;
  onOutcome: (outcome: OrdersOutcome) => void;
}

type Failure = Exclude<OrdersOutcome, { kind: 'ok' }>;

interface ViewState {
  orders?: Order[];
  loading: boolean;
  failure?: Failure;
}

function formatTotal(order: Order): string {
  try {
    return new Intl.NumberFormat(undefined, { style: 'currency', currency: order.currency }).format(order.total);
  } catch {
    return `${order.total} ${order.currency}`;
  }
}

function formatDate(placed: string): string {
  // A calendar date has no time zone: read it as UTC and print it as UTC, or it moves a day.
  return new Date(`${placed}T00:00:00Z`).toLocaleDateString(undefined, { timeZone: 'UTC' });
}

// #region component-load
export default function MyOrders(props: IMyOrdersProps): React.ReactElement {
  const [state, setState] = React.useState<ViewState>({ loading: false });
  const current = React.useRef<AbortController | undefined>(undefined);

  // Leaving the page, or the web part being removed, cancels whatever is in flight.
  React.useEffect(() => {
    const inFlight = current;
    return () => inFlight.current?.abort();
  }, []);

  const load = async (): Promise<void> => {
    current.current?.abort();
    const controller = new AbortController();
    current.current = controller;
    setState({ loading: true });
    let outcome: OrdersOutcome;
    try {
      const client = await props.createClient();
      outcome = await client.listMyOrders(controller.signal);
    } catch (e) {
      outcome = { kind: 'noResponse', message: e instanceof Error ? e.message : String(e) };
    }
    if (current.current !== controller) {
      return; // a newer request replaced this one
    }
    props.onOutcome(outcome);
    setState(outcome.kind === 'ok' ? { orders: outcome.orders, loading: false } : { loading: false, failure: outcome });
  };
  // #endregion

  const blocked = props.problems.length > 0;
  const described = state.failure ? describeOutcome(state.failure) : undefined;
  const status = state.loading ? 'Loading your orders.'
    : described ? described.title
    : state.orders ? (state.orders.length ? `${state.orders.length} orders.` : 'You have no orders.')
    : 'Your orders have not been loaded yet.';

  return (
    <section className={styles.myOrders} aria-labelledby="my-orders-heading">
      <h2 id="my-orders-heading" className={styles.heading}>{props.heading}</h2>

      {blocked && (
        <MessageBar messageBarType={MessageBarType.warning} isMultiline>
          The web part will not call the API until these settings are corrected:
          <ul>{props.problems.map((p) => <li key={p}>{p}</li>)}</ul>
        </MessageBar>
      )}

      <div className={styles.actions}>
        <PrimaryButton text="Load my orders" onClick={() => { load().catch(() => undefined); }}
          disabled={blocked || state.loading} />
        <DefaultButton text="Cancel" onClick={() => current.current?.abort()} disabled={!state.loading} />
        {state.loading && <Spinner size={SpinnerSize.small} ariaLive="off" />}
      </div>

      <p role="status" className={styles.status}>{status}</p>

      {described && (
        <MessageBar
          messageBarType={state.failure!.kind === 'cancelled' ? MessageBarType.info : MessageBarType.error}
          isMultiline
          actions={described.canRetry
            ? <MessageBarButton onClick={() => { load().catch(() => undefined); }}>Try again</MessageBarButton>
            : undefined}
        >
          <strong>{described.title}</strong>
          {described.forAdministrator && (
            <span className={styles.administrator}>For the administrator: {described.forAdministrator}</span>
          )}
        </MessageBar>
      )}

      {state.orders && state.orders.length > 0 && (
        <table className={styles.table}>
          <caption className={styles.visuallyHidden}>Your orders</caption>
          <thead>
            <tr>
              <th scope="col">Order</th>
              <th scope="col">Item</th>
              <th scope="col">Status</th>
              <th scope="col">Placed</th>
              <th scope="col" className={styles.number}>Total</th>
            </tr>
          </thead>
          <tbody>
            {state.orders.map((order) => (
              <tr key={order.id}>
                <td>{order.id}</td>
                <td>{order.title}</td>
                <td>{order.status}</td>
                <td><time dateTime={order.placed}>{formatDate(order.placed)}</time></td>
                <td className={styles.number}>{formatTotal(order)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}
