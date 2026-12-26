package com.quickcode.module.platform.kafka;

import java.time.Duration;
import java.util.Properties;
import java.util.function.Function;
import org.apache.kafka.clients.producer.KafkaProducer;
import org.apache.kafka.clients.producer.ProducerConfig;
import org.apache.kafka.clients.producer.ProducerRecord;
import org.apache.kafka.common.serialization.StringSerializer;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.stereotype.Service;

@Service
public class KafkaProducerService implements AutoCloseable {

    private static final Logger log = LoggerFactory.getLogger(KafkaProducerService.class);

    private final String bootstrapServers;
    private final String clientId;
    private final Function<Properties, KafkaProducer<String, String>> producerFactory;
    private final Object producerLock = new Object();
    private volatile KafkaProducer<String, String> producer;
    private volatile boolean closed;

    @Autowired
    public KafkaProducerService() {
        this(
                firstNonBlank(
                        System.getenv("KAFKA_BOOTSTRAP_SERVERS"),
                        System.getenv("Kafka__BootstrapServers"),
                        ""),
                firstNonBlank(System.getenv("MODULE_NAME"), "Template0ModuleName"),
                KafkaProducer::new);
    }

    KafkaProducerService(String bootstrapServers, String clientId) {
        this(bootstrapServers, clientId, KafkaProducer::new);
    }

    KafkaProducerService(
            String bootstrapServers,
            String clientId,
            Function<Properties, KafkaProducer<String, String>> producerFactory) {
        this.bootstrapServers = bootstrapServers == null ? "" : bootstrapServers.trim();
        this.clientId = firstNonBlank(clientId, "Template0ModuleName");
        this.producerFactory = producerFactory;
        if (this.bootstrapServers.isBlank()) {
            log.warn("Kafka producer: BootstrapServers is not configured");
            return;
        }
        log.info(
                "Kafka producer configured (lazy connect). BootstrapServers={}",
                this.bootstrapServers);
    }

    public void produce(String topic, String key, String message) {
        if (bootstrapServers.isBlank() || closed) {
            return;
        }
        try {
            KafkaProducer<String, String> activeProducer = getOrCreateProducer();
            activeProducer.send(new ProducerRecord<>(topic, key, message)).get();
            log.debug("Kafka message delivered. Topic={} Key={}", topic, key);
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt();
            log.error("Kafka produce interrupted. Topic={} Key={}", topic, key, ex);
            throw new IllegalStateException("Kafka produce failed", ex);
        } catch (Exception ex) {
            log.error("Kafka produce failed. Topic={} Key={}", topic, key, ex);
            throw new IllegalStateException("Kafka produce failed", ex);
        }
    }

    private KafkaProducer<String, String> getOrCreateProducer() {
        KafkaProducer<String, String> current = producer;
        if (current != null) {
            return current;
        }
        synchronized (producerLock) {
            if (closed) {
                throw new IllegalStateException("Kafka producer is closed");
            }
            if (producer == null) {
                producer = producerFactory.apply(buildProperties());
                log.info("Kafka producer initialized. BootstrapServers={}", bootstrapServers);
            }
            return producer;
        }
    }

    private Properties buildProperties() {
        Properties props = new Properties();
        props.put(ProducerConfig.BOOTSTRAP_SERVERS_CONFIG, bootstrapServers);
        props.put(ProducerConfig.CLIENT_ID_CONFIG, clientId);
        props.put(ProducerConfig.KEY_SERIALIZER_CLASS_CONFIG, StringSerializer.class.getName());
        props.put(ProducerConfig.VALUE_SERIALIZER_CLASS_CONFIG, StringSerializer.class.getName());
        props.put(ProducerConfig.ACKS_CONFIG, "all");
        props.put(ProducerConfig.RETRIES_CONFIG, 3);
        props.put(ProducerConfig.REQUEST_TIMEOUT_MS_CONFIG, (int) Duration.ofSeconds(30).toMillis());
        props.put(ProducerConfig.MAX_BLOCK_MS_CONFIG, (int) Duration.ofSeconds(10).toMillis());
        return props;
    }

    @Override
    public void close() {
        KafkaProducer<String, String> toClose;
        synchronized (producerLock) {
            closed = true;
            toClose = producer;
            producer = null;
        }
        if (toClose != null) {
            toClose.close(Duration.ofSeconds(5));
        }
    }

    public boolean isEnabled() {
        return !bootstrapServers.isBlank() && !closed;
    }

    private static String firstNonBlank(String... values) {
        for (String v : values) {
            if (v != null && !v.isBlank()) {
                return v.trim();
            }
        }
        return "";
    }
}
